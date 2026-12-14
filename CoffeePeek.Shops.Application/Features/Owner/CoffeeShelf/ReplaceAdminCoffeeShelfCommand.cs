using CoffeePeek.Contract.Dtos.CoffeeShop;

namespace CoffeePeek.Shops.Application.Features.Owner.CoffeeShelf;

public sealed record ReplaceAdminCoffeeShelfCommand(
    Guid ShopId, Guid AdminUserId, long ExpectedRevision, ShopCoffeeShelfSelection[] Items);
