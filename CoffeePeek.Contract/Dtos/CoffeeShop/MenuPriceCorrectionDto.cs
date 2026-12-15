namespace CoffeePeek.Contract.Dtos.CoffeeShop;

public sealed record MenuPriceCorrectionDto(string Slug, decimal OriginalPrice, decimal Price);
