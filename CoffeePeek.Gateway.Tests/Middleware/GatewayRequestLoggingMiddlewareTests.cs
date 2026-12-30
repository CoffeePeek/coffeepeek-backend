using System.Net.Sockets;
using CoffeePeek.Gateway.Middleware;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Yarp.ReverseProxy.Forwarder;

namespace CoffeePeek.Gateway.Tests.Middleware;

public class GatewayRequestLoggingMiddlewareTests
{
    [Theory]
    [InlineData(StatusCodes.Status200OK, null)]
    [InlineData(StatusCodes.Status401Unauthorized, null)]
    [InlineData(StatusCodes.Status400BadRequest, null)]
    [InlineData(StatusCodes.Status403Forbidden, LogLevel.Warning)]
    [InlineData(StatusCodes.Status429TooManyRequests, LogLevel.Warning)]
    [InlineData(StatusCodes.Status500InternalServerError, LogLevel.Error)]
    public async Task InvokeAsync_LogsOnlyActionableResponses(int statusCode, LogLevel? expectedLevel)
    {
        var logger = new RecordingLogger();
        var middleware = new GatewayRequestLoggingMiddleware(context =>
        {
            context.Response.StatusCode = statusCode;
            return Task.CompletedTask;
        }, logger);
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Post;
        context.Request.Path = "/api/tokens";

        await middleware.InvokeAsync(context);

        if (expectedLevel is { } level)
            logger.Levels.Should().ContainSingle().Which.Should().Be(level);
        else
            logger.Levels.Should().BeEmpty();
    }

    [Theory]
    [InlineData("/api/v1/shops", 1999, false)]
    [InlineData("/api/v1/shops", 2000, true)]
    [InlineData("/realtime/session", 60000, false)]
    [InlineData("/health", 60000, false)]
    public async Task InvokeAsync_ReportsSlowSuccessfulRequests(string path, int milliseconds, bool expectedLog)
    {
        var logger = new RecordingLogger();
        var clock = new ManualClock();
        var middleware = new GatewayRequestLoggingMiddleware(_ =>
        {
            clock.Now += milliseconds;
            return Task.CompletedTask;
        }, logger, clock);
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Get;
        context.Request.Path = path;

        await middleware.InvokeAsync(context);

        Assert.Equal(expectedLog ? [LogLevel.Warning] : [], logger.Levels);
        if (expectedLog)
            Assert.Contains($"slow GET route=n/a cluster=n/a → 200 ({milliseconds}ms)", logger.Messages[0]);
    }

    [Fact]
    public async Task InvokeAsync_RecordsForwardingCauseWithoutLoggingTheRequestUrl()
    {
        var logger = new RecordingLogger();
        var middleware = new GatewayRequestLoggingMiddleware(context =>
        {
            context.Response.StatusCode = StatusCodes.Status502BadGateway;
            context.Features.Set<IForwarderErrorFeature>(new ForwarderFailure());
            return Task.CompletedTask;
        }, logger);
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Get;
        context.Request.Path = "/api/v1/check-ins/private-id";
        context.Request.QueryString = new QueryString("?token=private-token");

        await middleware.InvokeAsync(context);

        logger.Messages.Should().ContainSingle().Which.Should().Contain("forwarder=Request")
            .And.Contain("SocketException").And.Contain("ConnectionRefused").And.NotContain("private-");
    }

    [Theory]
    [InlineData(true, ForwarderError.ResponseBodyCanceled, false)]
    [InlineData(true, ForwarderError.RequestBodyCanceled, false)]
    [InlineData(true, ForwarderError.RequestCanceled, false)]
    [InlineData(false, ForwarderError.ResponseBodyCanceled, true)]
    [InlineData(true, ForwarderError.Request, true)]
    public async Task InvokeAsync_OnlyOmitsConfirmedClientCancellation(bool aborted, ForwarderError error, bool expectedLog)
    {
        var logger = new RecordingLogger();
        var context = new DefaultHttpContext { RequestAborted = new CancellationToken(aborted) };
        var middleware = new GatewayRequestLoggingMiddleware(ctx =>
        {
            ctx.Response.StatusCode = StatusCodes.Status502BadGateway;
            ctx.Features.Set<IForwarderErrorFeature>(new ForwarderFailure(error, new TaskCanceledException()));
            return Task.CompletedTask;
        }, logger);

        await middleware.InvokeAsync(context);

        Assert.Equal(expectedLog ? 1 : 0, logger.Levels.Count);
    }

    private sealed class ManualClock : TimeProvider
    {
        public long Now { get; set; }
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Now;
    }

    private sealed class ForwarderFailure(ForwarderError error = ForwarderError.Request, Exception? exception = null) : IForwarderErrorFeature
    {
        public ForwarderError Error => error;
        public Exception Exception { get; } = exception ?? new HttpRequestException("private-details",
            new SocketException((int)SocketError.ConnectionRefused));
    }

    private sealed class RecordingLogger : ILogger<GatewayRequestLoggingMiddleware>
    {
        public List<LogLevel> Levels { get; } = [];
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Levels.Add(logLevel);
            Messages.Add(formatter(state, exception));
        }

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new();

            public void Dispose() { }
        }
    }
}
