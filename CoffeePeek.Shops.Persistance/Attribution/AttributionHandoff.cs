namespace CoffeePeek.Shops.Persistance.Attribution;
/// <summary>Protected functional handoff; no user, SDK or device identifiers.</summary>
public sealed record AttributionHandoff(string Channel, string? Code, Guid? TouchId, DateTimeOffset ExpiresAtUtc);
