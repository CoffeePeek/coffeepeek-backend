namespace CoffeePeek.Gateway.OperationalLogging;

public sealed record LogPage(
    IReadOnlyList<LogEntry> Items,
    long Total,
    int Page,
    int PageSize,
    long TotalPages);
