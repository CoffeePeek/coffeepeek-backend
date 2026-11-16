using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Serilog;
using Serilog.Events;

namespace CoffeePeek.Shared.Web.Logging;

public static class RequestLoggingExtensions
{
    public static bool IsHealthCheckPath(PathString path) =>
        path.StartsWithSegments("/health") || path.StartsWithSegments("/alive");

    public static WebApplication UseCoffeePeekRequestLogging(this WebApplication app)
    {
        app.UseSerilogRequestLogging(options =>
        {
            // RequestPath can carry opaque identifiers or signed URLs. The archive stores
            // the rendered message, so do not put raw paths in the request summary.
            options.MessageTemplate = "HTTP {RequestMethod} {RouteTemplate} responded {StatusCode} in {Elapsed:0.0000} ms";
            options.EnrichDiagnosticContext = (diagnostic, context) =>
                diagnostic.Set("RouteTemplate", (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ??
                    (context.Features.Get<IExceptionHandlerFeature>()?.Endpoint as RouteEndpoint)?.RoutePattern.RawText ?? "unmatched");
            options.GetLevel = (httpContext, _, ex) =>
            {
                if (httpContext.Items.ContainsKey("CoffeePeek.ExceptionLogged"))
                    return LogEventLevel.Verbose;

                if (ex is not null)
                    return LogEventLevel.Error;

                if (IsHealthCheckPath(httpContext.Request.Path))
                    return LogEventLevel.Verbose;

                if (httpContext.Response.StatusCode >= 500)
                    return LogEventLevel.Error;

                // Only authorization denials and throttling are useful as routine request
                // events. Other 4xx responses are expected validation or missing resources.
                return httpContext.Response.StatusCode is 403 or 429
                    ? LogEventLevel.Warning
                    : LogEventLevel.Verbose;
            };
        });

        return app;
    }
}
