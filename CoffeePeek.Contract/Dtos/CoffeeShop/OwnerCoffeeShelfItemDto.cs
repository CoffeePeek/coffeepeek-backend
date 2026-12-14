namespace CoffeePeek.Contract.Dtos.CoffeeShop;

public sealed record OwnerCoffeeShelfItemDto(string CoffeeSlug, string CoffeeName, int WeightGrams, bool IsAvailable);
