using Microsoft.AspNetCore.Http;
using Serilog.Core;
using Serilog.Events;

namespace CoffeePeek.Shared.Web.Logging;

/// <summary>Adds the identifier returned to the client to every entry written while its request is handled.</summary>
internal sealed class CorrelationIdEnricher(IHttpContextAccessor requests) : ILogEventEnricher
{
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        if (requests.HttpContext is { } context)
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("CorrelationId", CorrelationId.Resolve(context)));
    }
}
