namespace CoffeePeek.Gateway.OperationalLogging;

public sealed record LogResolutionRequest(string?[]? Ids, bool? Resolved);
