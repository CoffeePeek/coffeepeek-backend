namespace CoffeePeek.Shared.Web.Logging;

/// <summary>A single redacted event stored in the operational log archive.</summary>
public sealed record OperationalLogEntry(
    DateTimeOffset TimestampUtc,
    string Service,
    string Level,
    string Category,
    int? EventId,
    string Message,
    string? Exception,
    string? CorrelationId,
    string? TraceId);
