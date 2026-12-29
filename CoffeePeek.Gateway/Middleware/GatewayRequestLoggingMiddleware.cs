using System.Net.Sockets;
using CoffeePeek.Shared.Web.Logging;
using Yarp.ReverseProxy.Forwarder;
using Yarp.ReverseProxy.Model;

namespace CoffeePeek.Gateway.Middleware;

/// <summary>
/// Middleware that logs actionable proxy failures with:
/// - Correlation ID
/// - HTTP method and matched route
/// - Matched YARP route ID and cluster ID
/// - Response status code
/// - Elapsed time in milliseconds
/// Records only server failures, actionable access/rate-limit responses and slow requests.
/// </summary>
public class GatewayRequestLoggingMiddleware(RequestDelegate next, ILogger<GatewayRequestLoggingMiddleware> logger,
    TimeProvider? clock = null)
{
    public static readonly TimeSpan SlowRequest = TimeSpan.FromSeconds(2);
    private readonly TimeProvider clock = clock ?? TimeProvider.System;

    public async Task InvokeAsync(HttpContext context)
    {
        if (RequestLoggingExtensions.IsHealthCheckPath(context.Request.Path))
        {
            await next(context);
            return;
        }

        var started = clock.GetTimestamp();

        await next(context);

        var correlationId = CorrelationId.Resolve(context);

        // YARP sets IReverseProxyFeature on the HttpContext after routing
        // For non-proxied requests (health checks, Scalar UI), the feature won't be available
        var proxyFeature = context.Features.Get<IReverseProxyFeature>();
        var routeId = proxyFeature?.Route.Config.RouteId ?? "n/a";
        var clusterId = proxyFeature?.Cluster?.Config.ClusterId ?? "n/a";

        var statusCode = context.Response.StatusCode;
        var method = context.Request.Method;
        var duration = clock.GetElapsedTime(started);
        var elapsed = (long)duration.TotalMilliseconds;

        if (statusCode >= 500)
        {
            var forwardingFailure = context.GetForwarderErrorFeature();
            var exception = forwardingFailure?.Exception?.GetBaseException();
            // A disconnected client can make YARP report 502 while copying the body.
            // Keep timeouts and upstream failures when the client has not cancelled.
            if (context.RequestAborted.IsCancellationRequested && exception is OperationCanceledException &&
                forwardingFailure?.Error is ForwarderError.RequestCanceled or
                    ForwarderError.RequestBodyCanceled or ForwarderError.ResponseBodyCanceled)
                return;

            logger.LogError(
                "Gateway [{CorrelationId}] {Method} route={RouteId} cluster={ClusterId} → {StatusCode} ({Elapsed}ms), " +
                "forwarder={ForwarderError} cause={FailureType} socket={SocketError}",
                correlationId, method, routeId, clusterId, statusCode, elapsed,
                forwardingFailure?.Error, exception?.GetType().Name, (exception as SocketException)?.SocketErrorCode);
        }
        else if (statusCode is StatusCodes.Status403Forbidden or StatusCodes.Status429TooManyRequests)
        {
            logger.LogWarning(
                "Gateway [{CorrelationId}] {Method} route={RouteId} cluster={ClusterId} → {StatusCode} ({Elapsed}ms)",
                correlationId, method, routeId, clusterId, statusCode, elapsed);
        }
        // Realtime connections stay open by design. A slow client can also make a request slow.
        else if (duration >= SlowRequest && !context.Request.Path.StartsWithSegments("/realtime"))
        {
            logger.LogWarning(
                "Gateway [{CorrelationId}] slow {Method} route={RouteId} cluster={ClusterId} → {StatusCode} ({Elapsed}ms)",
                correlationId, method, routeId, clusterId, statusCode, elapsed);
        }
    }
}
