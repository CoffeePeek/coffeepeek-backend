using System.Text.Json.Serialization;

namespace CoffeePeek.Contract.Dtos.CoffeeShop;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ShopCoffeeShelfChange(
    [property: JsonRequired] string ShelfVersion,
    [property: JsonRequired] ShopCoffeeShelfSelection[] Items);
