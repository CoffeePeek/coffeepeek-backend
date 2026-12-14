using CoffeePeek.Contract.Dtos.CoffeeShop;

namespace CoffeePeek.Contract.Events.Moderation;

public sealed record ApplyShopCoffeeShelfChangeV1(
    Guid RequestId, Guid ShopId, Guid ReviewerId, ShopCoffeeShelfChange Change);
