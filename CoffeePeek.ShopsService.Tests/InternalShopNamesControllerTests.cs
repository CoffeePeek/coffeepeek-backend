using CoffeePeek.Contract.Dtos.Internal;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.ShopsService.Controllers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Moq;

namespace CoffeePeek.ShopsService.Tests;

public sealed class InternalShopNamesControllerTests
{
    [Theory]
    [InlineData("found")]
    [InlineData("missing")]
    [InlineData("untrusted")]
    public async Task ShopName_RequiresServiceAuthAndMatchesRequestedShop(string scenario)
    {
        var id = Guid.NewGuid();
        var ct = TestContext.Current.CancellationToken;
        var shops = new Mock<IQueryCoffeeShopRepository>(MockBehavior.Strict);
        var controller = new InternalShopNamesController(shops.Object,
            Options.Create(new GatewayAuthOptions { SecretKey = "shop-test" }))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        if (scenario != "untrusted")
        {
            controller.Request.Headers[GatewayHeaderConsts.XGatewayAuth] = "shop-test";
            shops.Setup(s => s.GetShopNamesByIdsAsync(It.Is<IEnumerable<Guid>>(ids => ids.Single() == id), ct))
                .ReturnsAsync(new Dictionary<Guid, string> { [scenario == "found" ? id : Guid.NewGuid()] = "Кофеёк" });
        }

        var result = await controller.Get(id, ct);

        if (scenario == "untrusted")
        {
            Assert.IsType<UnauthorizedResult>(result);
            shops.VerifyNoOtherCalls();
        }
        else if (scenario == "missing") Assert.IsType<NotFoundResult>(result);
        else Assert.Equal(new ShopNameDto(id, "Кофеёк"), Assert.IsType<OkObjectResult>(result).Value);
    }
}
