using System.Text.Json.Serialization;

namespace CoffeePeek.Contract.Dtos.CoffeeShop;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ShopCoffeeShelfSelection(
    [property: JsonRequired] string CoffeeSlug,
    [property: JsonRequired] int WeightGrams,
    [property: JsonRequired] bool IsAvailable);
