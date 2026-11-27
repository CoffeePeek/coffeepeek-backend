namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>Attribution-owned short transactions; no database lock is held during HTTP calls.</summary>
public interface IAttributionOutboxStore
{
    Task<AttributionOutboxLease?> LeaseAsync(int batchSize, TimeSpan duration, CancellationToken ct);
    Task<AttributionDeliveryItem[]> ReadAsync(AttributionOutboxLease lease, CancellationToken ct);
    Task<AttributionSendPermit> PrepareSendAsync(AttributionOutboxLease lease, Guid[] eventIds, CancellationToken ct);
    Task CompleteAsync(AttributionOutboxLease lease, IReadOnlyCollection<AttributionDeliveryOutcome> outcomes, CancellationToken ct);
    Task CancelAccountAsync(Guid accountId, CancellationToken ct);
    Task<AttributionOutboxStatus> StatusAsync(CancellationToken ct);
    Task<Dictionary<Guid, Guid?>> ShareOwnersAsync(Guid[] ids, CancellationToken ct);
}
