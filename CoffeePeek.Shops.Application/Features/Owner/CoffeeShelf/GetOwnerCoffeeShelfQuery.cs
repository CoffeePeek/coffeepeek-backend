namespace CoffeePeek.Shops.Application.Features.Owner.CoffeeShelf;

public sealed record GetOwnerCoffeeShelfQuery(Guid ShopId, Guid OwnerUserId);
