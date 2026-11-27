using CoffeePeek.Account.Application.Features.Analytics;
using CoffeePeek.AccountService.Controllers;
using CoffeePeek.Contract.Dtos.Attribution;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Moq;
namespace CoffeePeek.Account.Infrastructure.Tests;

public sealed class InternalAttributionAccountsControllerTests
{
    [Fact]
    public async Task OnlyTrustedServiceCanReadExistingAccountPreference()
    {
        var ct = TestContext.Current.CancellationToken;
        var actor = Guid.NewGuid();
        var account = new AttributionAccountDto(actor, DateTimeOffset.UtcNow, false, "revision-1");
        const string secret = "local-test-attribution-service-secret-at-least-32";
        var reader = new Mock<IAttributionAccountReader>(MockBehavior.Strict);
        var controller = new InternalAttributionAccountsController(reader.Object, Microsoft.Extensions.Options.Options.Create(new GatewayAuthOptions { SecretKey = secret }))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        Assert.IsType<UnauthorizedResult>(await controller.Get(actor, ct));
        reader.VerifyNoOtherCalls();
        controller.Request.Headers[GatewayHeaderConsts.XGatewayAuth] = secret;
        reader.Setup(x => x.GetAsync(actor, ct)).ReturnsAsync(account);
        Assert.Same(account, Assert.IsType<OkObjectResult>(await controller.Get(actor, ct)).Value);
        reader.Setup(x => x.GetAsync(actor, ct)).ReturnsAsync((AttributionAccountDto?)null);
        Assert.IsType<NotFoundResult>(await controller.Get(actor, ct));
    }
}
