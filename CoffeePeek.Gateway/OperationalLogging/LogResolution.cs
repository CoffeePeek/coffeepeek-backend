namespace CoffeePeek.Gateway.OperationalLogging;

public sealed record LogResolution(DateTimeOffset ResolvedAtUtc, Guid ResolvedBy);
