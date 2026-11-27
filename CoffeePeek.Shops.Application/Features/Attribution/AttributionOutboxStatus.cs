namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>Aggregate operational health, without event/account identifiers or payloads.</summary>
public sealed record AttributionOutboxStatus(long Pending, long DeadLetters, DateTimeOffset? OldestPendingAtUtc);
