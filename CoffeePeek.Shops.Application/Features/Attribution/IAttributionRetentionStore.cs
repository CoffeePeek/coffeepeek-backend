namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>Deletes or redacts one bounded page per retention category, even while collection is disabled.</summary>
public interface IAttributionRetentionStore
{
    Task<int> RunBatchAsync(int batchSize, CancellationToken ct);
}
