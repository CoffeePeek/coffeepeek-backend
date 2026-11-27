namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>One terminal or retry result for every submitted event; no raw remote error body.</summary>
public sealed record AttributionCaptureResult(AttributionDeliveryOutcome[] Outcomes, DateTimeOffset? RetryAfterUtc = null);
