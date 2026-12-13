using CoffeePeek.Contract.Dtos.CoffeeShop;
using DomainShop = CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate.CoffeeShop;

namespace CoffeePeek.Shops.Application.Features.Owner.CoffeeShelf;

public interface IOwnerCoffeeShelfStore
{
    Task<OwnerCoffeeShelfDto?> ReadAsync(Guid shopId, Guid ownerId, CancellationToken ct);
    Task<DomainShop?> LockOwnedShopAsync(Guid shopId, Guid ownerId, CancellationToken ct);
    Task<ShopCoffeePack[]> PublishedPacksAsync(ShopCoffeeShelfSelection[] items, CancellationToken ct);
    Task<bool> ReplaceAsync(Guid shopId, IReadOnlyDictionary<(Guid ProductId, int Weight), bool> next, CancellationToken ct);
}
