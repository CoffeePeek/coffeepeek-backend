namespace CoffeePeek.AccountService.Routing;

/// <summary>Keep token URLs consistent with the case-sensitive refresh cookie path.</summary>
public sealed class CanonicalTokenPathMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Path.StartsWithSegments(TokenEndpointPaths.Root, StringComparison.OrdinalIgnoreCase, out var remaining) &&
            !context.Request.Path.StartsWithSegments(TokenEndpointPaths.Root, StringComparison.Ordinal))
        {
            context.Response.Redirect(
                context.Request.PathBase + TokenEndpointPaths.Root + remaining + context.Request.QueryString,
                permanent: false, preserveMethod: true);
            return Task.CompletedTask;
        }

        return next(context);
    }
}
