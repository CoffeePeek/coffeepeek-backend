using Microsoft.AspNetCore.Http;

namespace CoffeePeek.Shared.Web.Logging;

/// <summary>The request identifier shared by the client, the gateway and the services.</summary>
public static class CorrelationId
{
    public const string HeaderName = "X-Correlation-Id";
    private const int MaximumLength = 128;

    /// <summary>
    /// Clients control the header and it ends up in the log archive, so only a short plain identifier is accepted.
    /// </summary>
    public static string Resolve(HttpContext context)
    {
        var values = context.Request.Headers[HeaderName];
        return values is [{ Length: > 0 and <= MaximumLength } value] &&
               value.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.' or ':')
            ? value
            : context.TraceIdentifier;
    }
}
