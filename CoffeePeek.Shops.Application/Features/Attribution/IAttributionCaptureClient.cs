namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>A single HTTP attempt; durable retries belong only to the Attribution outbox.</summary>
public interface IAttributionCaptureClient
{
    Task<AttributionCaptureResult> SendAsync(Guid requestId, int attempt, IReadOnlyDictionary<Guid, string> events, CancellationToken ct);
}
