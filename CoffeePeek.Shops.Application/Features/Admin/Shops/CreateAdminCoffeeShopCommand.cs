using System.Text.Json.Serialization;
using CoffeePeek.Contract.Dtos.Schedule;
using CoffeePeek.Shops.Application.Features.CoffeeShop.ShopProfile;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;

namespace CoffeePeek.Shops.Application.Features.Admin.Shops;

public record CreateAdminShopLocation(Guid CityId, string Address,
    [property: JsonRequired] decimal Latitude, [property: JsonRequired] decimal Longitude);

public record CreateAdminCoffeeShopRequest(
    string Name,
    Contract.Enums.PriceRange PriceRange,
    CreateAdminShopLocation Location,
    string? Description = null,
    CoffeeShopStatus? Status = null,
    ShopContactsPatch? Contacts = null,
    IReadOnlyList<ScheduleDto>? Schedules = null,
    ShopCatalogsPatch? Catalogs = null,
    bool IsNew = false,
    Contract.Enums.CoffeeShopType? Type = null,
    Guid[]? TagIds = null,
    bool IsHidden = false,
    int? CoffeeWave = null);

public record CreateAdminCoffeeShopCommand(CreateAdminCoffeeShopRequest Request, Guid AdminId);
