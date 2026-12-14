using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Kernel.Geocoding;
using CoffeePeek.Shared.Kernel.Options;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Admin.Shops;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.ShopTagAggregate;
using CoffeePeek.Shops.Domain.Entities;
using CoffeePeek.ShopsService.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Moq;
using Wolverine;

namespace CoffeePeek.ShopsService.Tests;

public class CreateAdminShopTests
{
    private readonly Mock<IQueryCoffeeShopRepository> shops = new();
    private readonly Guid actor = Guid.NewGuid();
    private readonly City city = new("Минск");

    private CreateAdminCoffeeShopRequest Valid() =>
        new(" Café ", Contract.Enums.PriceRange.Moderate, new(city.Id, " Тест 1 ", 53.9m, 27.5m),
            IsNew: true, Type: Contract.Enums.CoffeeShopType.Specialty, TagIds: [Guid.NewGuid()]);

    private Task<Response<AdminPublishedShopDto>> Run(CreateAdminCoffeeShopRequest request, bool active = true)
    {
        var cities = new Mock<IQueryCityRepository>();
        cities.Setup(c => c.GetById(city.Id, default)).ReturnsAsync(city);
        var tags = new Mock<IQueryShopTagRepository>();
        tags.Setup(t => t.AllExistAndActiveAsync(It.IsAny<IReadOnlyCollection<Guid>>(), default)).ReturnsAsync(active);
        return CreateAdminCoffeeShopHandler.Handle(new(request, actor), shops.Object, cities.Object,
            Mock.Of<IQueryEquipmentRepository>(), Mock.Of<IQueryCoffeeBeanRepository>(), Mock.Of<IQueryRoasterRepository>(),
            Mock.Of<IQueryBrewMethodRepository>(), tags.Object, Mock.Of<IMessageBus>(),
            Options.Create(new MediaPublicUrlOptions()), Mock.Of<IAddressGeocoder>(), default);
    }

    [Fact]
    public async Task AdminOnly_CreatesNamedShopWithAuthenticatedCreatorAndNoOwnershipOrModeration()
    {
        var controller = typeof(AdminCoffeeShopsController);
        Assert.Contains(controller.GetCustomAttributes(false).OfType<AuthorizeAttribute>(), a => a.Policy == RoleConsts.Admin);
        var action = controller.GetMethod(nameof(AdminCoffeeShopsController.CreateShop))!;
        Assert.Empty(action.GetCustomAttributes(false).OfType<AllowAnonymousAttribute>());
        Assert.Single(action.GetCustomAttributes(false).OfType<HttpPostAttribute>());
        var request = Valid() with { CoffeeWave = 4 };
        var result = await Run(request);
        Assert.True(result.IsSuccess);
        var shop = result.Data!;
        Assert.Equal("Café", shop.Name);
        Assert.Equal("Тест 1", shop.Location!.Address);
        Assert.Equal(53.9m, shop.Location.Latitude);
        Assert.Null(shop.ModerationId);
        Assert.Null(shop.OwnerUserId);
        Assert.Equal(actor, shop.CreatorId);
        Assert.True(shop.IsNew);
        Assert.Equal(4, shop.CoffeeWave);
        Assert.Equal(request.TagIds, shop.TagIds);
        var bus = new Mock<IMessageBus>();
        var context = new Mock<IUserContext>();
        context.Setup(c => c.GetUserIdOrThrow()).Returns(actor);
        bus.Setup(b => b.InvokeAsync<Response<AdminPublishedShopDto>>(
            It.Is<CreateAdminCoffeeShopCommand>(c => c.AdminId == actor && c.Request == request),
            It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>())).ReturnsAsync(result);
        var response = await new AdminCoffeeShopsController(bus.Object, context.Object).CreateShop(request, TestContext.Current.CancellationToken);
        Assert.Equal(201, Assert.IsType<CreatedAtActionResult>(response).StatusCode);
    }

    [Fact]
    public async Task InvalidOrDuplicate_DoesNotTrackShop()
    {
        var request = Valid();
        Assert.Equal(400, (await Run(request with { Name = " " })).StatusCode);
        Assert.Equal(400, (await Run(request with { CoffeeWave = 5 })).StatusCode);
        Assert.Equal(400, (await Run(request with { Location = request.Location with { Latitude = 100 } })).StatusCode);
        Assert.Equal(400, (await Run(request with { Location = request.Location with { CityId = Guid.NewGuid() } })).StatusCode);
        Assert.Equal(400, (await Run(request, false)).StatusCode);
        shops.Setup(s => s.IsDuplicateForCreateAsync(city.Id, "Café", "Тест 1", default)).ReturnsAsync(true);
        Assert.Equal(409, (await Run(request)).StatusCode);
        shops.Verify(s => s.Add(It.IsAny<CoffeeShop>()), Times.Never);
    }
}
