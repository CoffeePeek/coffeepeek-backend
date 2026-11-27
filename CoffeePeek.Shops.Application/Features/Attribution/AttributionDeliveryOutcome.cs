namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>Only bounded machine codes are persisted; raw ingestion errors never enter logs or storage.</summary>
public sealed record AttributionDeliveryOutcome(Guid EventId, string State, string Code, int? HttpStatus = null, DateTimeOffset? NextAttemptAtUtc = null);
