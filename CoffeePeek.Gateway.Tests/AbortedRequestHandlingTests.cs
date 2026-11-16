using CoffeePeek.Shared.Web.Handlers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Xunit;

namespace CoffeePeek.Gateway.Tests;

public sealed class AbortedRequestHandlingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisconnectBeforeOrDuringErrorResponse_DoesNotThrowOrLogServerFailure(bool duringWrite)
    {
        using var disconnect = new CancellationTokenSource();
        var context = Context(disconnect.Token);
        var logger = new RecordingLogger();
        context.Response.Body = new DisconnectingStream(disconnect, duringWrite);
        if (!duringWrite) disconnect.Cancel();

        Assert.True(await Handler(logger).TryHandleAsync(context,
            new BadHttpRequestException("Unexpected end of request content."), disconnect.Token));
        Assert.Equal(499, context.Response.StatusCode);
        Assert.DoesNotContain(LogLevel.Error, logger.Levels);
    }

    [Fact]
    public async Task UnrelatedServerFailureIsStillLoggedWhenClientDisconnects()
    {
        using var disconnect = new CancellationTokenSource();
        disconnect.Cancel();
        var logger = new RecordingLogger();
        var context = Context(disconnect.Token);
        Assert.True(await Handler(logger).TryHandleAsync(context, new InvalidOperationException("server defect"), disconnect.Token));
        Assert.Contains(LogLevel.Error, logger.Levels);
    }

    [Fact]
    public async Task ResponseCancellationWithoutClientDisconnect_IsNotHidden()
    {
        using var disconnect = new CancellationTokenSource();
        var context = Context(disconnect.Token);
        context.Response.Body = new DisconnectingStream(disconnect, false);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await Handler(new RecordingLogger()).TryHandleAsync(context,
                new BadHttpRequestException("Bad body"), disconnect.Token));
    }

    private static GlobalExceptionHandler Handler(ILogger<GlobalExceptionHandler> logger) =>
        new(logger, new TestEnvironment());

    private static DefaultHttpContext Context(CancellationToken ct)
    {
        var services = new ServiceCollection();
        services.AddOptions();
        return new DefaultHttpContext
        {
            RequestAborted = ct,
            RequestServices = services.BuildServiceProvider()
        };
    }

    private sealed class RecordingLogger : ILogger<GlobalExceptionHandler>
    {
        public List<LogLevel> Levels { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Levels.Add(level);
    }

    private sealed class TestEnvironment : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "Tests";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = "";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class DisconnectingStream(CancellationTokenSource disconnect, bool cancelOnWrite) : MemoryStream
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (cancelOnWrite) disconnect.Cancel();
            return ValueTask.FromException(new OperationCanceledException(disconnect.Token));
        }
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }
}
