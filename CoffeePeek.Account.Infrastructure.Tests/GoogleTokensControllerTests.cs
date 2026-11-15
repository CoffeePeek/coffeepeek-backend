using CoffeePeek.Account.Application.Features.Auth.OAuthLogin;
using CoffeePeek.AccountService.Controllers;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Kernel.Response;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Wolverine;

namespace CoffeePeek.Account.Infrastructure.Tests;

public sealed class GoogleTokensControllerTests
{
    [Fact]
    public async Task GoogleLogin_ForwardsRequestCancellationToWolverine()
    {
        using var cancellation = new CancellationTokenSource();
        var bus = new Mock<IMessageBus>(MockBehavior.Strict);
        bus.Setup(b => b.InvokeAsync<Response<GoogleLoginResponse>>(It.IsAny<GoogleLoginCommand>(), cancellation.Token, null))
            .ReturnsAsync(Response<GoogleLoginResponse>.Error("Invalid token"));
        var controller = new TokensController(bus.Object, Mock.Of<IUserContext>())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        await controller.GoogleLogin(new GoogleLoginCommand("invalid-token"), cancellation.Token);

        bus.VerifyAll();
        Assert.Equal(0, controller.Response.Headers.SetCookie.Count);
    }

    [Fact]
    public void GoogleLogin_AdvertisesServiceUnavailableInOpenApi()
    {
        var responses = typeof(TokensController).GetMethod(nameof(TokensController.GoogleLogin))!
            .GetCustomAttributes(typeof(ProducesResponseTypeAttribute), inherit: true)
            .Cast<ProducesResponseTypeAttribute>();
        Assert.Contains(responses, response => response.StatusCode == 503 && response.Type == typeof(ErrorResponse));
    }
}
