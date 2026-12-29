using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Xml;
using CoffeePeek.MediaService.Configuration;
using CoffeePeek.MediaService.Services;
using CoffeePeek.MediaService.Services.Variants;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Minio.DataModel.Result;
using Minio.Exceptions;
using Moq;

namespace CoffeePeek.MediaService.Tests;

public sealed class StorageAuditDiagnosticsTests
{
    private const string Secret = "https://private.example/secret-object?credential=secret-token";

    [Theory]
    [InlineData(403, "AccessDenied")]
    [InlineData(403, "InvalidAccessKeyId")]
    [InlineData(404, "NoSuchBucket")]
    [InlineData(500, "InternalError")]
    public void SdkHttpStatusAndAllowlistedS3CodesArePreservedWithoutSensitiveResponseFields(int status, string code)
    {
        var failure = Failure(StorageError((HttpStatusCode)status, code));

        Assert.Equal(StorageAuditFailureKind.Storage, failure.Kind);
        Assert.Equal(status, failure.HttpStatus);
        Assert.Equal(code, failure.S3Code);
        Assert.Contains(code, failure.SafeDescription);
        Assert.DoesNotContain("private", failure.SafeDescription);
        Assert.DoesNotContain("secret", failure.SafeDescription);
    }

    [Fact]
    public void UnknownS3CodeCannotCopyAnEndpointOrObjectKeyIntoDiagnostics()
    {
        var failure = Failure(StorageError(HttpStatusCode.Forbidden, Secret));

        Assert.Equal("Other", failure.S3Code);
        Assert.Equal(403, failure.HttpStatus);
        Assert.DoesNotContain("private", failure.SafeDescription);
        Assert.DoesNotContain("secret", failure.SafeDescription);
        Assert.True(failure.SafeDescription.Length < 100);
    }

    [Theory]
    [InlineData(SocketError.TryAgain)]
    [InlineData(SocketError.HostNotFound)]
    [InlineData(SocketError.ConnectionRefused)]
    public void SocketErrorsRetainOnlyTheirBoundedEnum(SocketError socket)
    {
        var error = new HttpRequestException(Secret, new SocketException((int)socket));
        var failure = Failure(error);

        Assert.Equal(StorageAuditFailureKind.Network, failure.Kind);
        Assert.Equal(socket, failure.SocketError);
        Assert.Contains(socket.ToString(), failure.SafeDescription);
        Assert.DoesNotContain("secret", failure.SafeDescription);
    }

    [Fact]
    public void DeadlineTimeoutAndCallerCancellationRemainDistinct()
    {
        var error = new TaskCanceledException(Secret);

        Assert.Equal(StorageAuditFailureKind.Timeout, Failure(error).Kind);
        Assert.Equal(StorageAuditFailureKind.Cancelled,
            StorageAuditFailure.FromException(error, new CancellationToken(true)).Kind);
        Assert.Equal(StorageAuditFailureKind.Timeout,
            Failure(new TimeoutException(Secret)).Kind);
    }

    [Fact]
    public void TlsProtocolAndUnknownFailuresDoNotUseExceptionMessagesOrCustomTypeNames()
    {
        Assert.Equal(StorageAuditFailureKind.Tls,
            Failure(new HttpRequestException(Secret, new AuthenticationException(Secret))).Kind);
        Assert.Equal(StorageAuditFailureKind.Protocol, Failure(new XmlException(Secret)).Kind);
        Assert.Equal(StorageAuditFailureKind.Protocol,
            Failure(new HttpRequestException(HttpRequestError.InvalidResponse, Secret)).Kind);
        var unknown = Failure(new Exception(Secret));
        Assert.Equal(StorageAuditFailureKind.Unknown, unknown.Kind);
        Assert.Equal("Unknown", unknown.SafeDescription);
    }

    [Fact]
    public async Task OriginalStorageRetainsSafeFailureInBothErrorLogAndUnhealthyDescriptionUntilSuccess()
    {
        var storage = new Mock<IStorageService>();
        using var provider = new ServiceCollection().AddScoped(_ => storage.Object).BuildServiceProvider();
        var state = new CheckInStorageState(TimeProvider.System);
        var logs = new CaptureLogger<CheckInStorageMonitor>();
        using var monitor = new CheckInStorageMonitor(provider.GetRequiredService<IServiceScopeFactory>(), state,
            TimeProvider.System, logs);
        var ct = TestContext.Current.CancellationToken;
        storage.Setup(s => s.IsCheckInBucketPrivateAsync(ct)).ThrowsAsync(StorageError(HttpStatusCode.Forbidden, "AccessDenied"));
        await monitor.AuditAsync(ct);
        Assert.False(state.IsReady);
        Assert.Equal(StorageAuditFailureKind.Storage, state.LastFailure!.Kind);
        var health = await monitor.CheckHealthAsync(new(), ct);
        Assert.Equal(HealthStatus.Unhealthy, health.Status);
        Assert.Contains("HTTP=403", health.Description);
        Assert.Contains("S3=AccessDenied", health.Description);
        Assert.Contains(logs.Messages, item => item.Level == LogLevel.Error && item.Text.Contains("S3=AccessDenied"));
        Assert.All(logs.Messages, item => { Assert.DoesNotContain("secret", item.Text); Assert.Null(item.Error); });
        Assert.DoesNotContain("private.example", health.Description);

        storage.Setup(s => s.IsCheckInBucketPrivateAsync(ct)).ThrowsAsync(new TaskCanceledException(Secret));
        await monitor.AuditAsync(ct);
        Assert.Equal(StorageAuditFailureKind.Timeout, state.LastFailure!.Kind);
        Assert.Contains("Failure=Timeout", (await monitor.CheckHealthAsync(new(), ct)).Description);

        storage.Setup(s => s.IsCheckInBucketPrivateAsync(ct)).ReturnsAsync(false);
        await monitor.AuditAsync(ct);
        Assert.Equal(StorageAuditFailureKind.PolicyUnverified, state.LastFailure!.Kind);
        Assert.Null(state.LastFailure.HttpStatus);
        Assert.Null(state.LastFailure.S3Code);

        storage.Setup(s => s.IsCheckInBucketPrivateAsync(ct)).ReturnsAsync(true);
        await monitor.AuditAsync(ct);
        Assert.True(state.IsReady);
        Assert.Null(state.LastFailure);
        Assert.Equal("None", state.SafeFailureDescription);
        Assert.Equal(HealthStatus.Healthy, (await monitor.CheckHealthAsync(new(), ct)).Status);
    }

    [Fact]
    public async Task VariantStorageHealthRetainsSafeHttpFailureAndClearsItOnlyAfterSuccessfulAudit()
    {
        var reader = new Mock<IPhotoVariantReader>();
        using var provider = new ServiceCollection().AddSingleton(reader.Object).BuildServiceProvider();
        var state = new PhotoVariantReadState(TimeProvider.System);
        var logs = new CaptureLogger<PhotoVariantReadMonitor>();
        using var monitor = new PhotoVariantReadMonitor(provider.GetRequiredService<IServiceScopeFactory>(), state,
            Options.Create(new PhotoVariantOptions { ReadEnabled = true }), TimeProvider.System, logs);
        var ct = TestContext.Current.CancellationToken;
        reader.Setup(r => r.AuditPrivacyAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException(Secret, null, HttpStatusCode.Forbidden));
        await monitor.AuditAsync(ct);
        Assert.False(state.Lease.IsReady);
        var health = await monitor.CheckHealthAsync(new(), ct);
        Assert.Equal(HealthStatus.Unhealthy, health.Status);
        Assert.Contains("HTTP=403", health.Description);
        Assert.DoesNotContain("private.example", health.Description);
        Assert.All(logs.Messages, item => { Assert.DoesNotContain("secret", item.Text); Assert.Null(item.Error); });

        reader.Setup(r => r.AuditPrivacyAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new TaskCanceledException(Secret));
        await monitor.AuditAsync(ct);
        Assert.Equal(StorageAuditFailureKind.Timeout, state.Lease.LastFailure!.Kind);
        reader.Setup(r => r.AuditPrivacyAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        await monitor.AuditAsync(ct);
        Assert.True(state.Lease.IsReady);
        Assert.Null(state.Lease.LastFailure);
        Assert.Equal(HealthStatus.Healthy, (await monitor.CheckHealthAsync(new(), ct)).Status);
    }

    [Fact]
    public void LeaseExpiryDoesNotKeepAStaleFailureOrPermitReads()
    {
        var clock = new Clock();
        var state = new CheckInStorageState(clock);
        Assert.Equal("Unverified", state.SafeFailureDescription);
        state.Invalidate(Failure(new TimeoutException(Secret)));
        Assert.False(state.IsReady);
        state.MarkVerified(clock.GetTimestamp());
        Assert.Null(state.LastFailure);
        Assert.True(state.IsReady);
        clock.Advance(CheckInStorageState.MaximumAge);
        Assert.False(state.IsReady);
        Assert.Equal("LeaseExpired", state.SafeFailureDescription);
        Assert.Throws<CoffeePeek.Shared.Kernel.Exceptions.ServiceUnavailableException>(state.RequireReady);
    }

    [Fact]
    public void OnlyTimeoutAndNetworkFailuresAreTransient()
    {
        Assert.True(Failure(new TaskCanceledException(Secret)).IsTransient);
        Assert.True(Failure(new HttpRequestException(Secret, new SocketException((int)SocketError.ConnectionRefused))).IsTransient);
        Assert.True(Failure(new IOException(Secret)).IsTransient);

        Assert.False(StorageAuditFailure.PolicyUnverified.IsTransient);
        Assert.False(StorageAuditFailure.Unverified.IsTransient);
        Assert.False(StorageAuditFailure.FromException(new TaskCanceledException(Secret), new CancellationToken(true)).IsTransient);
        Assert.False(Failure(StorageError(HttpStatusCode.Forbidden, "AccessDenied")).IsTransient);
        Assert.False(Failure(StorageError(HttpStatusCode.ServiceUnavailable, "ServiceUnavailable")).IsTransient);
        Assert.False(Failure(new HttpRequestException(Secret, null, HttpStatusCode.BadGateway)).IsTransient);
        Assert.False(Failure(new HttpRequestException(Secret, new AuthenticationException(Secret))).IsTransient);
        Assert.False(Failure(new XmlException(Secret)).IsTransient);
        Assert.False(Failure(new Exception(Secret)).IsTransient);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TransientFailuresKeepTheLeaseOnlyUntilItExpires(bool variants)
    {
        using var audit = new AuditFixture(variants);
        await audit.RunAsync(null);
        Assert.True(audit.State.IsReady);

        audit.Clock.Advance(TimeSpan.FromSeconds(10));
        await audit.RunAsync(new TaskCanceledException(Secret));
        Assert.True(audit.State.IsReady);
        Assert.Equal(HealthStatus.Healthy, await audit.HealthAsync());
        Assert.Equal(LogLevel.Warning, Assert.Single(audit.Levels));

        // Failed audits must not renew the lease: it still ends 30 seconds after the success.
        audit.Clock.Advance(TimeSpan.FromSeconds(19));
        await audit.RunAsync(new IOException(Secret));
        Assert.True(audit.State.IsReady);
        audit.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.False(audit.State.IsReady);
        await audit.RunAsync(new TaskCanceledException(Secret));
        Assert.False(audit.State.IsReady);
        Assert.Equal("Timeout", audit.State.SafeFailureDescription);
        Assert.Equal(HealthStatus.Unhealthy, await audit.HealthAsync());
        Assert.Equal([LogLevel.Warning, LogLevel.Warning, LogLevel.Error], audit.Levels);

        await audit.RunAsync(null);
        Assert.True(audit.State.IsReady);
        Assert.Null(audit.State.LastFailure);
        Assert.Equal(HealthStatus.Healthy, await audit.HealthAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NonPrivateBucketRevokesAValidLeaseAndATimeoutCannotRestoreIt(bool variants)
    {
        using var audit = new AuditFixture(variants);
        await audit.RunAsync(null);
        await audit.RunNotPrivateAsync();
        Assert.False(audit.State.IsReady);
        Assert.Equal(LogLevel.Error, Assert.Single(audit.Levels));

        await audit.RunAsync(new TaskCanceledException(Secret));
        Assert.False(audit.State.IsReady);
        await audit.RunAsync(null);
        Assert.True(audit.State.IsReady);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnOutageIsLoggedWhenItStartsPersistsAndEnds(bool variants)
    {
        using var audit = new AuditFixture(variants);
        for (var i = 0; i < 29; i++) await audit.RunAsync(new TaskCanceledException(Secret));
        Assert.Equal([LogLevel.Error], audit.Levels);
        await audit.RunAsync(new TaskCanceledException(Secret));
        Assert.Equal([LogLevel.Error, LogLevel.Error], audit.Levels);

        await audit.RunAsync(null);
        await audit.RunAsync(null);
        Assert.Equal([LogLevel.Error, LogLevel.Error, LogLevel.Information], audit.Levels);
        await audit.RunNotPrivateAsync();
        Assert.Equal(LogLevel.Error, audit.Levels.Last());
        Assert.Equal(4, audit.Levels.Count());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StartupFailsWhenTheFirstAuditTimesOut(bool variants)
    {
        using var audit = new AuditFixture(variants);
        await Assert.ThrowsAsync<CoffeePeek.Shared.Kernel.Exceptions.ServiceUnavailableException>(
            () => audit.StartAsync(new TaskCanceledException(Secret)));
        Assert.False(audit.State.IsReady);
        Assert.Equal(LogLevel.Error, Assert.Single(audit.Levels));
    }

    private static StorageAuditFailure Failure(Exception error) =>
        StorageAuditFailure.FromException(error, TestContext.Current.CancellationToken);

    private static ErrorResponseException StorageError(HttpStatusCode status, string code)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Secret);
        using var response = new HttpResponseMessage(status)
        {
            Content = new StringContent("<Error><Message>secret-token private-object</Message></Error>")
        };
        return new ErrorResponseException(new ErrorResponse
        {
            Code = code, Message = Secret, Resource = "/private-object", Key = "secret-object", HostId = "secret-host"
        }, new ResponseResult(request, response));
    }

    /// <summary>Drives either monitor with the same audit outcomes.</summary>
    private sealed class AuditFixture : IDisposable
    {
        private readonly Mock<IStorageService> storage = new();
        private readonly Mock<IPhotoVariantReader> reader = new();
        private readonly ServiceProvider provider;
        private readonly CheckInStorageMonitor original;
        private readonly PhotoVariantReadMonitor variant;
        private readonly CaptureLogger<CheckInStorageMonitor> originalLogs = new();
        private readonly CaptureLogger<PhotoVariantReadMonitor> variantLogs = new();
        private readonly bool variants;

        public AuditFixture(bool variants)
        {
            this.variants = variants;
            provider = new ServiceCollection().AddSingleton(storage.Object).AddSingleton(reader.Object).BuildServiceProvider();
            var scopes = provider.GetRequiredService<IServiceScopeFactory>();
            var originalState = new CheckInStorageState(Clock);
            var variantState = new PhotoVariantReadState(Clock);
            State = variants ? variantState.Lease : originalState;
            original = new CheckInStorageMonitor(scopes, originalState, Clock, originalLogs);
            variant = new PhotoVariantReadMonitor(scopes, variantState,
                Options.Create(new PhotoVariantOptions { ReadEnabled = true }), Clock, variantLogs);
        }

        public Clock Clock { get; } = new();
        public CheckInStorageState State { get; }
        public IEnumerable<LogLevel> Levels => (variants ? variantLogs.Messages : originalLogs.Messages).Select(m => m.Level);

        public Task RunAsync(Exception? error)
        {
            Setup(error);
            return AuditAsync();
        }

        public Task RunNotPrivateAsync()
        {
            // The variant reader reports a public bucket by throwing; see PhotoVariantReader.AuditPrivacyAsync.
            Setup(new InvalidOperationException("Variants bucket is not private."));
            storage.Setup(s => s.IsCheckInBucketPrivateAsync(It.IsAny<CancellationToken>())).ReturnsAsync(false);
            return AuditAsync();
        }

        public Task StartAsync(Exception error)
        {
            Setup(error);
            var ct = TestContext.Current.CancellationToken;
            return variants ? variant.StartAsync(ct) : original.StartAsync(ct);
        }

        public async Task<HealthStatus> HealthAsync()
        {
            IHealthCheck check = variants ? variant : original;
            return (await check.CheckHealthAsync(new(), TestContext.Current.CancellationToken)).Status;
        }

        public void Dispose()
        {
            original.Dispose();
            variant.Dispose();
            provider.Dispose();
        }

        private Task AuditAsync()
        {
            var ct = TestContext.Current.CancellationToken;
            return variants ? variant.AuditAsync(ct) : original.AuditAsync(ct);
        }

        private void Setup(Exception? error)
        {
            storage.Setup(s => s.IsCheckInBucketPrivateAsync(It.IsAny<CancellationToken>()))
                .Returns(error is null ? Task.FromResult(true) : Task.FromException<bool>(error));
            reader.Setup(r => r.AuditPrivacyAsync(It.IsAny<CancellationToken>()))
                .Returns(error is null ? Task.CompletedTask : Task.FromException(error));
        }
    }

    private sealed class CaptureLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Text, Exception? Error)> Messages { get; } = [];
        public bool IsEnabled(LogLevel logLevel) => true;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public void Log<TState>(LogLevel level, EventId id, TState value, Exception? error, Func<TState, Exception?, string> format)
            => Messages.Add((level, format(value, error), error));
    }

    private sealed class Clock : TimeProvider
    {
        private long ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => ticks;
        public void Advance(TimeSpan span) => ticks += span.Ticks;
    }
}
