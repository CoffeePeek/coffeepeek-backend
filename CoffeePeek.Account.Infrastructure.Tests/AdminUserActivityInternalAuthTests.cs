using CoffeePeek.Contract.Dtos.Admin;
using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shops.Application.Features.Admin.Stats;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using ShopsController = CoffeePeek.ShopsService.Controllers.InternalAdminUserActivityController;
using ModerationController = CoffeePeek.ModerationService.Controllers.InternalAdminUserActivityController;

namespace CoffeePeek.Account.Infrastructure.Tests;

public sealed class AdminUserActivityInternalAuthTests
{
    [Fact]
    public async Task UntrustedCallerCannotReadPrivateActivityOrResolveAuthors()
    {
        var source = new Mock<IAdminUserActivitySourceReader>(); var edits = new Mock<IAdminUserEditActivityReader>();
        var auth = Microsoft.Extensions.Options.Options.Create(new GatewayAuthOptions { SecretKey = "test-internal-key" });
        var shops = new ShopsController(source.Object, auth) { ControllerContext = new() { HttpContext = new DefaultHttpContext() } };
        var moderation = new ModerationController(edits.Object, auth) { ControllerContext = new() { HttpContext = new DefaultHttpContext() } };
        Assert.IsType<UnauthorizedResult>(await shops.Get(null, null, TestContext.Current.CancellationToken));
        Assert.IsType<UnauthorizedResult>(await shops.GetPublic(null, null, TestContext.Current.CancellationToken));
        Assert.IsType<UnauthorizedResult>(await moderation.Edits(new([]), TestContext.Current.CancellationToken));
        source.VerifyNoOtherCalls(); edits.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task TrustedCallerPassesExplicitUtcBoundsToPrivateReader()
    {
        var ct = TestContext.Current.CancellationToken; var source = new Mock<IAdminUserActivitySourceReader>();
        var from = DateTimeOffset.Parse("2026-12-07T00:00:00+03:00"); var to = from.AddDays(1);
        source.Setup(s => s.ReadAsync(from.UtcDateTime, to.UtcDateTime, ct)).ReturnsAsync(new AdminUserActivitySourceDto([], [], []));
        var controller = new ShopsController(source.Object, Microsoft.Extensions.Options.Options.Create(new GatewayAuthOptions { SecretKey = "test-internal-key" }))
            { ControllerContext = new() { HttpContext = new DefaultHttpContext() } };
        controller.Request.Headers[GatewayHeaderConsts.XGatewayAuth] = "test-internal-key";
        Assert.IsType<OkObjectResult>(await controller.Get(from, to, ct));
        source.Verify(s => s.ReadAsync(from.UtcDateTime, to.UtcDateTime, ct), Times.Once);
        Assert.IsType<BadRequestObjectResult>(await controller.Get(to, from, ct));

        var visible = new AdminUserActivitySourceDto([], [], []);
        source.Setup(s => s.ReadPublicAsync(from.UtcDateTime, to.UtcDateTime, ct)).ReturnsAsync(visible);
        Assert.Same(visible, Assert.IsType<OkObjectResult>(await controller.GetPublic(from, to, ct)).Value);
    }
}
