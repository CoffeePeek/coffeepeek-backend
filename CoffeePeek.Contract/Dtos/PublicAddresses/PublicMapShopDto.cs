using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Contract.Dtos.Contact;
using CoffeePeek.Contract.Dtos.Menu;
using CoffeePeek.Contract.Dtos.Schedule;
using CoffeePeek.Contract.Dtos.Shop;
using CoffeePeek.Contract.Enums;

namespace CoffeePeek.Contract.Dtos.PublicAddresses;

public sealed record PublicMapShopDto(PublicAddressDto Address, decimal Latitude, decimal Longitude, string Title,
    CoffeeShopType? Type, PublicAddressDto? PrimaryZone, int? CoffeeWave = null);
