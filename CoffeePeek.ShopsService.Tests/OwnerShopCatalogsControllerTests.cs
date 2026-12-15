using CoffeePeek.Contract.Dtos.Internal;
using CoffeePeek.Contract.Dtos.Shop;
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
using CoffeePeek.ShopsService.Controllers;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Wolverine;

namespace CoffeePeek.ShopsService.Tests;

public sealed class OwnerShopCatalogsControllerTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task CatalogsAreReadOnlyAfterExactOwnerAndShopCheck(bool ownsShop, bool catalogFails)
    {
        var user = new Mock<IUserContext>(MockBehavior.Strict);
        var bus = new Mock<IMessageBus>(MockBehavior.Strict);
        var ownerId = Guid.NewGuid();
        var shopId = Guid.NewGuid();
        var catalogId = Guid.NewGuid();
        var ct = TestContext.Current.CancellationToken;
        user.Setup(x => x.GetUserIdOrThrow()).Returns(ownerId);
        bus.Setup(x => x.InvokeAsync<Response<AdminPublishedShopDto>>(
            new GetOwnerCoffeeShopByIdQuery(shopId, ownerId), ct, It.IsAny<TimeSpan?>()))
            .ReturnsAsync(ownsShop
                ? Response<AdminPublishedShopDto>.Success(
                    new(shopId, "Shop", Guid.NewGuid(), default, null, null, ownerId, null, default, false, []))
                : Response<AdminPublishedShopDto>.Error(System.Net.HttpStatusCode.NotFound, "Shop not found."));

        if (ownsShop)
        {
            bus.Setup(x => x.InvokeAsync<Response<GetCitiesResponse>>(new GetCitiesCommand(), ct, It.IsAny<TimeSpan?>()))
                .ReturnsAsync(catalogFails
                    ? Response<GetCitiesResponse>.Error(System.Net.HttpStatusCode.ServiceUnavailable, "Unavailable")
                    : Response<GetCitiesResponse>.Success(new([new CityDto { Id = catalogId, Name = "City" }])));
            bus.Setup(x => x.InvokeAsync<Response<GetAllEquipmentResponse>>(new GetAllEquipmentCommand(), ct, It.IsAny<TimeSpan?>()))
                .ReturnsAsync(Response<GetAllEquipmentResponse>.Success(new([new EquipmentDto { Id = catalogId, Name = "Machine", Brand = "Brand", Model = "Model" }])));
            bus.Setup(x => x.InvokeAsync<Response<GetAllCoffeeBeansResponse>>(new GetAllBeansCommand(), ct, It.IsAny<TimeSpan?>()))
                .ReturnsAsync(Response<GetAllCoffeeBeansResponse>.Success(new([new CoffeeBeansDto { Id = catalogId, Name = "Beans" }])));
            bus.Setup(x => x.InvokeAsync<Response<GetAllRoastersResponse>>(new GetAllRoastersCommand(), ct, It.IsAny<TimeSpan?>()))
                .ReturnsAsync(Response<GetAllRoastersResponse>.Success(new([new RoasterDto { Id = catalogId, Name = "Roaster", ProfileRevision = 42 }])));
            bus.Setup(x => x.InvokeAsync<Response<GetAllBrewMethodsResponse>>(new GetAllBrewMethodsCommand(), ct, It.IsAny<TimeSpan?>()))
                .ReturnsAsync(Response<GetAllBrewMethodsResponse>.Success(new([new BrewMethodDto { Id = catalogId, Name = "Filter" }])));
            bus.Setup(x => x.InvokeAsync<Response<GetShopTagsResponse>>(new GetShopTagsCommand(), ct, It.IsAny<TimeSpan?>()))
                .ReturnsAsync(Response<GetShopTagsResponse>.Success(new([
                    new(ShopTagIds.PetFriendly, "pet_friendly", "Pets welcome", null, 0),
                    new(ShopTagIds.Specialty, "specialty", "Specialty", null, 1),
                    new(Guid.NewGuid(), "decaf", "Decaf", null, 2),
                    new(Guid.NewGuid(), "unknown", "Decaf", null, 3)])));

        }

        var result = await new OwnerShopCatalogsController(bus.Object, user.Object).Get(shopId, ct);
        if (!ownsShop)
        {
            Assert.IsType<NotFoundResult>(result);
            Assert.Single(bus.Invocations);
            return;
        }

        if (catalogFails)
        {
            var failure = Assert.IsType<ObjectResult>(result);
            Assert.Equal(503, failure.StatusCode);
            Assert.False(Assert.IsType<Response<OwnerShopCatalogsDto>>(failure.Value).IsSuccess);
            Assert.Equal(2, bus.Invocations.Count);
            return;
        }

        var payload = Assert.IsType<Response<OwnerShopCatalogsDto>>(Assert.IsType<OkObjectResult>(result).Value).Data!;
        Assert.Equal(new OwnerCatalogOption(catalogId, "City"), Assert.Single(payload.Cities));
        Assert.Equal(new OwnerEquipmentOption(catalogId, "Machine", "Brand", "Model"), Assert.Single(payload.Equipments));
        Assert.Equal(new OwnerCatalogOption(catalogId, "Beans"), Assert.Single(payload.Beans));
        Assert.Equal(new OwnerCatalogOption(catalogId, "Roaster"), Assert.Single(payload.Roasters));
        Assert.Equal(new OwnerCatalogOption(catalogId, "Filter"), Assert.Single(payload.BrewMethods));
        Assert.Equal(["Factual", "Editorial", "Factual", "Editorial"], payload.Tags.Select(x => x.Policy).ToArray());
        Assert.Equal(7, bus.Invocations.Count);
    }
}
