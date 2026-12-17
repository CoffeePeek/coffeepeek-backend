using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CoffeePeek.Contract.Dtos.Menu;
using CoffeePeek.Shared.Domain.Interfaces.Infrastructure;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Options;
using CoffeePeek.Shops.Application.Features.Admin.Menu;
using CoffeePeek.Shops.Application.Features.CoffeeShop.ShopProfile;
using CoffeePeek.Shops.Application.Services;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.MenuAggregate;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Moq;
using DomainCoffeeShop = CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate.CoffeeShop;
using ContractAvailability = CoffeePeek.Contract.Enums.MenuItemAvailability;

namespace CoffeePeek.Shops.Application.Tests.Features.Admin.Menu;

public class OwnerShopMenuHandlerTests
{
    private static readonly IOptions<MediaPublicUrlOptions> Media =
        Options.Create(new MediaPublicUrlOptions { PublicEndpoint = "https://media.example.com" });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Read_IsScopedToOwner_EvenWithoutStoredMenu(bool owned)
    {
        var ct = TestContext.Current.CancellationToken;
        var shopId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var menus = new Mock<IQueryShopMenuRepository>(MockBehavior.Strict);
        menus.Setup(x => x.GetForOwnerAsync(shopId, ownerId, ct)).ReturnsAsync((owned, (ShopMenu?)null));
        var drinks = new Mock<IQueryCoffeeDrinkRepository>();
        drinks.Setup(x => x.GetActiveAsync(ct)).ReturnsAsync([]);

        var response = await GetAdminShopMenuHandler.Handle(
            new GetAdminShopMenuQuery(shopId, ownerId), menus.Object, drinks.Object, Media, ct);

        response.IsSuccess.Should().Be(owned);
        if (!owned)
            response.StatusCode.Should().Be(404);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AdminRead_OpensEmptyMenuOnlyForAnExistingShop(bool shopExists)
    {
        var ct = TestContext.Current.CancellationToken;
        var shopId = Guid.NewGuid();
        var menus = new Mock<IQueryShopMenuRepository>(MockBehavior.Strict);
        menus.Setup(x => x.GetForAdminAsync(shopId, ct)).ReturnsAsync((shopExists, (ShopMenu?)null));
        var drinks = new Mock<IQueryCoffeeDrinkRepository>();
        drinks.Setup(x => x.GetActiveAsync(ct)).ReturnsAsync([
            CoffeeDrinkDefinition.CreateWithId(Guid.NewGuid(), "espresso", "Эспрессо", "Espresso", CoffeeDrinkCategory.Espresso, "espresso", 1)
        ]);

        var response = await GetAdminShopMenuHandler.Handle(
            new GetAdminShopMenuQuery(shopId), menus.Object, drinks.Object, Media, ct);

        response.IsSuccess.Should().Be(shopExists);
        if (shopExists)
        {
            response.Data!.Menu.InputRevision.Should().Be(0);
            response.Data.Menu.Photos.Should().BeEmpty();
            response.Data.Menu.Items.Should().ContainSingle()
                .Which.Availability.Should().Be(ContractAvailability.Unknown);
        }
        else
        {
            response.StatusCode.Should().Be(404);
        }
    }

    [Fact]
    public async Task Write_DoesNotUseAdminLookupOrApplyForNonOwner()
    {
        var ct = TestContext.Current.CancellationToken;
        var shopId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var shops = new Mock<ICoffeeShopRepository>(MockBehavior.Strict);
        shops.Setup(x => x.LockOwnedShopForMenuAsync(shopId, ownerId, ct)).ReturnsAsync((DomainCoffeeShop?)null);
        var apply = new Mock<IApplyShopMenuService>(MockBehavior.Strict);

        var response = await UpdateAdminShopMenuHandler.Handle(
            new UpdateAdminShopMenuCommand(shopId, [new UpdateShopMenuItemRequest("latte", ContractAvailability.Present, 5m)],
                false, ownerId, 0), shops.Object, new ShopPriceRangeWriter(), apply.Object,
            new Mock<IQueryCoffeeDrinkRepository>(MockBehavior.Strict).Object,
            new Mock<IQueryShopMenuRepository>(MockBehavior.Strict).Object,
            new Mock<IUnitOfWork>(MockBehavior.Strict).Object, Media, ct);

        response.StatusCode.Should().Be(404);
        apply.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Write_UsesCanonicalDrinkAndExpectedRevision()
    {
        var ct = TestContext.Current.CancellationToken;
        var ownerId = Guid.NewGuid();
        var shop = new DomainCoffeeShop(null, "Coffee", null, PriceRange.Moderate, ownerId);
        var menu = ShopMenu.Create(shop.Id);
        var drinkId = Guid.NewGuid();
        var shops = new Mock<ICoffeeShopRepository>(MockBehavior.Strict);
        shops.Setup(x => x.LockOwnedShopForMenuAsync(shop.Id, ownerId, ct)).ReturnsAsync(shop);
        var apply = new Mock<IApplyShopMenuService>(MockBehavior.Strict);
        apply.Setup(x => x.ApplyOwnerManualItemsAsync(shop.Id,
            It.Is<IReadOnlyList<ManualShopMenuItemUpdate>>(items => items.Single().DrinkDefinitionId == drinkId),
            ownerId, 7, null, ct)).ReturnsAsync(menu);

        var drinks = new Mock<IQueryCoffeeDrinkRepository>();
        drinks.Setup(x => x.GetActiveAsync(ct)).ReturnsAsync([
            CoffeeDrinkDefinition.CreateWithId(drinkId, "latte", "Латте", "Latte", CoffeeDrinkCategory.Espresso, "latte", 1)
        ]);
        var menus = new Mock<IQueryShopMenuRepository>();
        menus.Setup(x => x.GetByShopIdAsync(shop.Id, ct)).ReturnsAsync(menu);

        var response = await UpdateAdminShopMenuHandler.Handle(
            new UpdateAdminShopMenuCommand(shop.Id, [new UpdateShopMenuItemRequest("LATTE", ContractAvailability.Present, 5m)],
                false, ownerId, 7), shops.Object, new ShopPriceRangeWriter(), apply.Object, drinks.Object, menus.Object,
            new Mock<IUnitOfWork>().Object, Media, ct);

        response.IsSuccess.Should().BeTrue();
    }
}
