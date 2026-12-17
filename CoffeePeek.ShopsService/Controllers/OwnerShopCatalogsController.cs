using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Admin.Shops;
using CoffeePeek.Shops.Application.Features.Catalogs.GetAllBeans;
using CoffeePeek.Shops.Application.Features.Catalogs.GetAllBrewMethods;
using CoffeePeek.Shops.Application.Features.Catalogs.GetAllCities;
using CoffeePeek.Shops.Application.Features.Catalogs.GetAllEquipment;
using CoffeePeek.Shops.Application.Features.Catalogs.GetAllRoasters;
using CoffeePeek.Shops.Application.Features.Owner;
using CoffeePeek.Shops.Application.Features.Catalogs.GetShopTags;
using CoffeePeek.Shops.Domain.Aggregates.ShopTagAggregate;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace CoffeePeek.ShopsService.Controllers;

[ApiController]
[Route("api/owner/coffee-shops/{id:guid}/catalogs")]
[Authorize]
[Tags("Owner")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class OwnerShopCatalogsController(IMessageBus bus, IUserContext userContext) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<Response<OwnerShopCatalogsDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var owned = await bus.InvokeAsync<Response<AdminPublishedShopDto>>(
            new GetOwnerCoffeeShopByIdQuery(id, userContext.GetUserIdOrThrow()), ct);
        if (!owned.IsSuccess || owned.Data is null)
            return NotFound();

        // The underlying queries may use the same scoped database context.
        var cities = await bus.InvokeAsync<Response<GetCitiesResponse>>(new GetCitiesCommand(), ct);
        if (!cities.IsSuccess || cities.Data is null) return CatalogUnavailable();
        var equipment = await bus.InvokeAsync<Response<GetAllEquipmentResponse>>(new GetAllEquipmentCommand(), ct);
        if (!equipment.IsSuccess || equipment.Data is null) return CatalogUnavailable();
        var beans = await bus.InvokeAsync<Response<GetAllCoffeeBeansResponse>>(new GetAllBeansCommand(), ct);
        if (!beans.IsSuccess || beans.Data is null) return CatalogUnavailable();
        var roasters = await bus.InvokeAsync<Response<GetAllRoastersResponse>>(new GetAllRoastersCommand(), ct);
        if (!roasters.IsSuccess || roasters.Data is null) return CatalogUnavailable();
        var brewMethods = await bus.InvokeAsync<Response<GetAllBrewMethodsResponse>>(new GetAllBrewMethodsCommand(), ct);
        if (!brewMethods.IsSuccess || brewMethods.Data is null) return CatalogUnavailable();

        var tags = await bus.InvokeAsync<Response<GetShopTagsResponse>>(new GetShopTagsCommand(), ct);
        if (!tags.IsSuccess || tags.Data is null) return CatalogUnavailable();

        return Ok(Response<OwnerShopCatalogsDto>.Success(new(
            cities.Data.Cities.Select(x => new OwnerCatalogOption(x.Id, x.Name)).ToArray(),
            equipment.Data.Equipments.Select(x => new OwnerEquipmentOption(x.Id, x.Name, x.Brand, x.Model)).ToArray(),
            beans.Data.Beans.Select(x => new OwnerCatalogOption(x.Id, x.Name)).ToArray(),
            roasters.Data.Roasters.Select(x => new OwnerCatalogOption(x.Id, x.Name)).ToArray(),
            brewMethods.Data.BrewMethods.Select(x => new OwnerCatalogOption(x.Id, x.Name)).ToArray(),
            tags.Data.Tags.Select(x => new OwnerShopTagOption(x.Id, x.Name, x.Slug,
                OwnerShopTagPolicy.IsFactual(x.Id, x.Slug) ? "Factual" : "Editorial")).ToArray())));
    }
    private ObjectResult CatalogUnavailable() => StatusCode(StatusCodes.Status503ServiceUnavailable,
        Response<OwnerShopCatalogsDto>.Error(System.Net.HttpStatusCode.ServiceUnavailable, "Shop catalogs unavailable."));
}
