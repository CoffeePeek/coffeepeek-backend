namespace CoffeePeek.Gateway.OperationalLogging;

public sealed record LogEntry
{
    public DateTimeOffset TimestampUtc { get; init; }
    public string Service { get; init; } = string.Empty;
    public string Level { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public int? EventId { get; init; }
    public string Message { get; init; } = string.Empty;
    public string? Exception { get; init; }
    public string? CorrelationId { get; init; }
    public string? TraceId { get; init; }
    public string? Id { get; init; }
    public LogResolution? Resolution { get; init; }

    internal bool IsError() => Level.Equals("Error", StringComparison.OrdinalIgnoreCase) ||
                               Level.Equals("Fatal", StringComparison.OrdinalIgnoreCase);
}
