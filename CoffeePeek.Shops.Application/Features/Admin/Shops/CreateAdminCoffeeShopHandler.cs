using System.Net;
using CoffeePeek.Contract.Events.Shops;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Geocoding;
using CoffeePeek.Shared.Kernel.Options;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.CoffeeShop.ShopProfile;
using CoffeePeek.Shops.Domain;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.ShopTagAggregate;
using Microsoft.Extensions.Options;
using Wolverine;
using DomainShop = CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate.CoffeeShop;

namespace CoffeePeek.Shops.Application.Features.Admin.Shops;

public static class CreateAdminCoffeeShopHandler
{
    public static async Task<Response<AdminPublishedShopDto>> Handle(
        CreateAdminCoffeeShopCommand command,
        IQueryCoffeeShopRepository shops,
        IQueryCityRepository cities,
        IQueryEquipmentRepository equipment,
        IQueryCoffeeBeanRepository beans,
        IQueryRoasterRepository roasters,
        IQueryBrewMethodRepository brewMethods,
        IQueryShopTagRepository tags,
        IMessageBus bus,
        IOptions<MediaPublicUrlOptions> mediaOptions,
        IAddressGeocoder geocoder,
        CancellationToken ct)
    {
        static Response<AdminPublishedShopDto> Invalid(string message) =>
            Response<AdminPublishedShopDto>.Error(HttpStatusCode.BadRequest, message);

        var request = command.Request;
        var location = request.Location;
        if (command.AdminId == Guid.Empty)
            return Response<AdminPublishedShopDto>.Error(HttpStatusCode.Forbidden, "Admin identity is required.");
        if (location is null || location.CityId == Guid.Empty || string.IsNullOrWhiteSpace(location.Address) ||
            location.Address.Trim().Length > BusinessConstants.MaxLocationAddressLength)
            return Invalid("A valid city and address are required.");
        if (request.Schedules?.Any(day => day is null || day.Intervals?.Any(i => i is null) == true) == true)
            return Invalid("Invalid schedule.");
        var price = (PriceRange)request.PriceRange;
        var valid = DomainShop.ValidateDetails(request.Name, request.Description, price);
        if (valid.IsFailed)
            return Invalid(valid.Errors[0].Message);
        if (await cities.GetById(location.CityId, ct) is null)
            return Invalid("City was not found.");

        // Do not fabricate a moderation request, grant ownership or award submission points.
        var shop = new DomainShop(command.AdminId, request.Name.Trim(), request.Description, price, null);
        try
        {
            // A new venue has an explicit admin pin, not a stale pin from a previous address.
            shop.SetLocation(location.CityId, location.Address, location.Latitude, location.Longitude);
            shop.SetHidden(request.IsHidden);
            shop.SetNew(request.IsNew);
            shop.SetCoffeeWave(request.CoffeeWave);
            if (request.Status is { } status)
                shop.SetStatus(status);
            if (request.Type is { } type)
                shop.SetCoffeeFocus((CoffeeFocusType)(int)type);
            if (request.TagIds is { Length: > 0 } ids)
            {
                shop.SetTags(ids, command.AdminId);
                if (!await tags.AllExistAndActiveAsync(ids.Distinct().ToArray(), ct))
                    return Invalid("One or more tags do not exist or are inactive.");
            }

            var result = await ShopProfileApplier.ApplyAsync(shop,
                new ShopProfilePatch(null, request.Contacts, request.Schedules, request.Catalogs),
                cities, equipment, beans, roasters, brewMethods, geocoder, ct);
            if (result.IsFailed)
                return Invalid(result.Errors[0].Message);
        }
        catch (DomainException ex)
        {
            return Invalid(ex.Message);
        }

        if (await shops.IsDuplicateForCreateAsync(location.CityId, shop.Name, location.Address.Trim(), ct))
            return Response<AdminPublishedShopDto>.Error(HttpStatusCode.Conflict,
                "A coffee shop with this name and address already exists.");

        shops.Add(shop);
        await bus.PublishAsync(new ShopProfileCacheInvalidationRequested(shop.Id));
        if (!shop.IsHidden)
            await bus.PublishAsync(new ShopPublished(shop.Id, shop.Name, DateTime.UtcNow, location.CityId));
        return Response<AdminPublishedShopDto>.Success(AdminPublishedShopMapper.Map(shop, mediaOptions.Value));
    }
}
