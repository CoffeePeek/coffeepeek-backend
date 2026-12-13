using CoffeePeek.Contract.Dtos.CoffeeShop;

namespace CoffeePeek.Moderation.Application.Abstractions;

public interface IShopShelfPreflight
{
    Task<int> ValidateAsync(Guid shopId, string slug, ShopCoffeeShelfChange change, CancellationToken ct);
}
