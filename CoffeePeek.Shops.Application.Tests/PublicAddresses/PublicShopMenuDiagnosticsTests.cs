using System;
using System.Threading;
using System.Threading.Tasks;
using CoffeePeek.Contract.Dtos.CheckIns;
using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Contract.Dtos.Menu;
using CoffeePeek.Contract.Dtos.PublicAddresses;
using CoffeePeek.Contract.Enums;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Abstractions;
using CoffeePeek.Shops.Application.Features.CoffeeShop.GetCoffeeShop;
using CoffeePeek.Shops.Application.PublicAddresses;
using CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate;
using Moq;
using Wolverine;

namespace CoffeePeek.Shops.Application.Tests.PublicAddresses;

public sealed class PublicShopMenuDiagnosticsTests
{
    [Fact]
    public async Task PublicShop_KeepsTheMenuWithoutItsOcrDiagnostics()
    {
        var id = Guid.NewGuid();
        var address = new PublicAddressMetadata(id, "shop", "/coffee-shop/shop", 1);
        var addresses = new Mock<IPublicAddressService>();
        addresses.Setup(a => a.ResolveAsync(PublicAddressKind.CoffeeShop, "shop", It.IsAny<CancellationToken>()))
            .ReturnsAsync(address);
        addresses.Setup(a => a.GetForReadAsync(It.IsAny<PublicAddressKind>(), It.IsAny<Guid[]>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        var menu = new ShopMenuDto(null, "BYN", MenuParseStatus.Failed, "vision provider failed", PriceRange.Moderate,
            [new ShopMenuItemDto("latte", "Латте", "Latte", default, default, 5m, "BYN", default)], [], 7);
        var bus = new Mock<IMessageBus>();
        bus.Setup(b => b.InvokeAsync<Response<GetCoffeeShopResponse>>(It.IsAny<GetCoffeeShopQuery>(),
                It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync(Response<GetCoffeeShopResponse>.Success(
                new GetCoffeeShopResponse(new CoffeeShopDetailsDto { Id = id, Name = "Shop", Photos = [], Menu = menu })));
        var projector = new Mock<IPublicCheckInProjector>();
        projector.Setup(p => p.ProjectAsync(It.IsAny<UnifiedCheckInDto[]>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var service = new PublicDiscoveryService(addresses.Object, Mock.Of<IProfileAddressLookup>(),
            Mock.Of<ICoffeeShopQueries>(), Mock.Of<IQueryCheckInRepository>(), bus.Object, projector.Object);

        var shop = await service.GetShopAsync("shop", null, CancellationToken.None);

        var result = shop!.Menu!;
        Assert.Null(result.ParseError);
        Assert.Null(result.SuggestedPriceRange);
        Assert.Equal("latte", Assert.Single(result.Items).Slug);
        Assert.Equal(7, result.InputRevision);
    }
}
