using System.Text.Json.Serialization;
using CoffeePeek.Contract.Dtos.CoffeeShop;

namespace CoffeePeek.ShopsService.Controllers.Owner;

/// <summary>Complete replacement for a single branch. Every item must specify its own availability.</summary>
/// <param name="Items">Up to 100 unique canonical coffee slug and pack weight pairs.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReplaceOwnerCoffeeShelfRequest([property: JsonRequired] ShopCoffeeShelfSelection[] Items);
