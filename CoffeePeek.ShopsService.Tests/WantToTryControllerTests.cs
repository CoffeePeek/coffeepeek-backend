using System.Reflection;
using CoffeePeek.Contract.Dtos.Discovery;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Discovery;
using CoffeePeek.ShopsService.Controllers;
using CoffeePeek.ShopsService.Discovery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.Options;
using Moq;
using Wolverine;

namespace CoffeePeek.ShopsService.Tests;

public sealed class WantToTryControllerTests
{
    private readonly Guid owner = Guid.NewGuid();
    private readonly Mock<IWantToTryStore> store = new(MockBehavior.Strict);
    private readonly Mock<IMessageBus> bus = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void ListIsPrivate_AndErrorsUseTheDiscoveryContract()
    {
        var type = typeof(WantToTryController);
        Assert.NotNull(type.GetCustomAttribute<AuthorizeAttribute>());
        Assert.DoesNotContain(type.GetMethods(), m => m.GetCustomAttribute<AllowAnonymousAttribute>() != null);
        Assert.True(type.GetCustomAttribute<ResponseCacheAttribute>()!.NoStore);
        Assert.True(DiscoveryExceptionFilter.IsDiscoveryAction(new ControllerActionDescriptor { ControllerTypeInfo = type.GetTypeInfo() }));
    }

    [Fact]
    public async Task EveryActionUsesTheCallersIdentity()
    {
        var user = new Mock<IUserContext>();
        user.Setup(u => u.GetUserIdOrThrow()).Returns(owner);
        DiscoveryFavoriteItem[] items = [new() { Kind = "coffee_shop" }];
        store.Setup(s => s.ListAsync(owner, Ct)).ReturnsAsync(items);
        var controller = new WantToTryController(store.Object, user.Object, bus.Object);

        var list = Assert.IsType<OkObjectResult>(await controller.List(Ct));
        Assert.Same(items, Assert.IsType<Response<DiscoveryFavoriteItem[]>>(list.Value).Data);
        Assert.IsType<NoContentResult>(await controller.Add("first", Ct));
        Assert.IsType<NoContentResult>(await controller.Remove("second", Ct));

        bus.Verify(b => b.InvokeAsync(new SetWantToTryCommand(owner, "first", true), Ct, null), Times.Once);
        bus.Verify(b => b.InvokeAsync(new SetWantToTryCommand(owner, "second", false), Ct, null), Times.Once);
    }

    [Fact]
    public async Task InternalCount_RequiresTheServiceKey()
    {
        var controller = new InternalWantToTryController(store.Object, Options.Create(new GatewayAuthOptions { SecretKey = "service-key" }))
        { ControllerContext = new() { HttpContext = new DefaultHttpContext() } };
        Assert.IsType<UnauthorizedResult>(await controller.Get(owner, Ct));

        store.Setup(s => s.CountAsync(owner, Ct)).ReturnsAsync(3);
        controller.Request.Headers[GatewayHeaderConsts.XGatewayAuth] = "service-key";
        Assert.Equal(3, Assert.IsType<OkObjectResult>(await controller.Get(owner, Ct)).Value);
    }

    [Fact]
    public async Task InternalMonthLeaders_RequiresTheServiceKey()
    {
        var month = new CoffeePeek.Contract.Dtos.CheckIns.CheckInMonthLeadersDto(2, [Guid.NewGuid()]);
        var leaders = new Mock<CoffeePeek.Shops.Application.Features.Profiles.ICheckInMonthLeadersReader>(MockBehavior.Strict);
        var controller = new InternalCheckInMonthLeadersController(leaders.Object, Options.Create(new GatewayAuthOptions { SecretKey = "service-key" }))
        { ControllerContext = new() { HttpContext = new DefaultHttpContext() } };
        Assert.IsType<UnauthorizedResult>(await controller.Get(owner, Ct));

        leaders.Setup(l => l.ReadAsync(owner, Ct)).ReturnsAsync(month);
        controller.Request.Headers[GatewayHeaderConsts.XGatewayAuth] = "service-key";
        Assert.Same(month, Assert.IsType<OkObjectResult>(await controller.Get(owner, Ct)).Value);
    }
}
