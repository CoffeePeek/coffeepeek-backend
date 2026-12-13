using CoffeePeek.Contract.Dtos.CoffeeShop;

namespace CoffeePeek.Shops.Application.Features.Owner.CoffeeShelf;

public sealed record ReplaceOwnerCoffeeShelfCommand(
    Guid ShopId, Guid OwnerUserId, long ExpectedRevision, ShopCoffeeShelfSelection[] Items);
