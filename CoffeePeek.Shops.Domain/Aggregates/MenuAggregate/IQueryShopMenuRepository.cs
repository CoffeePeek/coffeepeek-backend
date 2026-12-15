namespace CoffeePeek.Shops.Domain.Aggregates.MenuAggregate;

public interface IQueryShopMenuRepository
{
    Task<(bool IsOwned, ShopMenu? Menu)> GetForOwnerAsync(Guid shopId, Guid ownerId, CancellationToken ct);
    Task<ShopMenu?> GetByShopIdAsync(Guid shopId, CancellationToken ct = default);
}
