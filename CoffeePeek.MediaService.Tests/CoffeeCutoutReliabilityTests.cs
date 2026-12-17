using System.Net;
using System.Net.Http.Headers;
using System.Text;
using CoffeePeek.MediaService.Configuration;
using CoffeePeek.MediaService.Data;
using CoffeePeek.MediaService.Services.CoffeeCutouts;
using CoffeePeek.Shared.Auth.Options;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CoffeePeek.MediaService.Tests;

public sealed class CoffeeCutoutReliabilityTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FlushAfterCommitAsync_StopsWaitingOnCancellation_AndObservesLateFaultsSafely()
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(40));

        await CoffeeCutoutJobs.FlushAfterCommitAsync(tcs.Task, Guid.NewGuid(), NullLogger.Instance, cts.Token);

        tcs.SetException(new InvalidOperationException("Simulated late RabbitMQ broker failure"));
        await Task.Delay(30, Ct);
    }

    [Fact]
    public async Task FlushAfterCommitAsync_DoesNotThrowWhenFlushFailsAfterCommit()
    {
        var faulted = Task.FromException(new InvalidOperationException("Simulated immediate broker error"));
        await CoffeeCutoutJobs.FlushAfterCommitAsync(faulted, Guid.NewGuid(), NullLogger.Instance, Ct);
    }

    [Fact]
    public async Task CandidateClient_ReadAsync_CancelsStalledResponseBodyWithinDeadline()
    {
        var handler = new StalledBodyHandler();
        using var http = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://shops.local/"),
            Timeout = TimeSpan.FromMilliseconds(120)
        };
        var client = new CoffeeCutoutCandidateClient(http, Options.Create(new GatewayAuthOptions { SecretKey = new string('a', 40) }));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.ReadAsync(null, 10, Ct));
    }

    [Fact]
    public async Task CandidateClient_ReadAsync_EnforcesResponseSizeLimit()
    {
        var handler = new OversizedBodyHandler();
        using var http = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://shops.local/"),
            Timeout = TimeSpan.FromSeconds(5)
        };
        var client = new CoffeeCutoutCandidateClient(http, Options.Create(new GatewayAuthOptions { SecretKey = new string('a', 40) }));

        await Assert.ThrowsAsync<InvalidDataException>(() => client.ReadAsync(null, 10, Ct));
    }

    [Fact]
    public async Task BackgroundSegmenter_DistinguishesBusyFromFailure()
    {
        var handler = new BusySegmenterHandler();
        using var http = new HttpClient(handler);
        var segmenter = new CoffeeBackgroundSegmenter(http, Options.Create(new CoffeeCutoutOptions
        {
            SegmenterEndpoint = "http://segmenter.local",
            SegmenterToken = new string('a', 32)
        }));

        handler.IncludeRetryAfter = true;
        await Assert.ThrowsAsync<CoffeeSegmenterBusyException>(() => segmenter.MaskAsync([1, 2, 3], Ct));

        handler.IncludeRetryAfter = false;
        await Assert.ThrowsAsync<HttpRequestException>(() => segmenter.MaskAsync([1, 2, 3], Ct));
    }

    [Fact]
    public void BackfillStatus_DoesNotExposeEfEntityType()
    {
        var runProperty = typeof(CoffeeCutoutBackfillStatus).GetProperty(nameof(CoffeeCutoutBackfillStatus.Run));
        Assert.NotNull(runProperty);
        Assert.Equal(typeof(CoffeeCutoutBackfillRunDto), runProperty!.PropertyType);
        Assert.NotEqual(typeof(CoffeeCutoutBackfillRun), runProperty.PropertyType);
    }

    private sealed class StalledBodyHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(new StalledStream())
            };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            return Task.FromResult(response);
        }
    }

    private sealed class StalledStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }
    }

    private sealed class BusySegmenterHandler : HttpMessageHandler
    {
        public bool IncludeRetryAfter { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            {
                Content = new StringContent("busy", Encoding.UTF8, "text/plain")
            };
            if (IncludeRetryAfter)
                response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(2));
            return Task.FromResult(response);
        }
    }

    private sealed class OversizedBodyHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(new byte[2 * 1024 * 1024 + 1])
            };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            return Task.FromResult(response);
        }
    }
}
