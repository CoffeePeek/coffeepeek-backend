namespace CoffeePeek.Contract.Dtos.CoffeeShop;

public sealed record OwnerCoffeeShelfDto(long Revision, OwnerCoffeeShelfItemDto[] Items);
