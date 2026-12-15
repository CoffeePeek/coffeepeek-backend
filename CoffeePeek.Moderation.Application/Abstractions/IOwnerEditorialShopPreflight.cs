using CoffeePeek.Contract.Dtos.CoffeeShop;

namespace CoffeePeek.Moderation.Application.Abstractions;

public interface IOwnerEditorialShopPreflight
{
    Task<int> ValidateAsync(Guid shopId, Guid ownerId, OwnerEditorialShopChange change, CancellationToken ct);
}
