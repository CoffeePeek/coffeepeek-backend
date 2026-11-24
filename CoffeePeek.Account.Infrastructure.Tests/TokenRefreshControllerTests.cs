using System.Net;
using CoffeePeek.Account.Application.Features.Auth.RefreshToken;
using CoffeePeek.AccountService.Controllers;
using CoffeePeek.AccountService.Controllers.Contracts;
using CoffeePeek.AccountService.Routing;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shared.Kernel.Response;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MsOptions = Microsoft.Extensions.Options.Options;
using Moq;

namespace CoffeePeek.Account.Infrastructure.Tests;

public sealed class TokenRefreshControllerTests
{
    [Theory]
    [InlineData("PUT", "/api/Tokens", "/api/tokens")]
    [InlineData("POST", "/api/Tokens/apple/callback", "/api/tokens/apple/callback")]
    [InlineData("DELETE", "/API/TOKENS/native", "/api/tokens/native")]
    public async Task MixedCaseTokenPath_RedirectsBeforeReadingCookiesAndPreservesMethod(string method, string path, string canonical)
    {
        var invoked = false;
        var middleware = new CanonicalTokenPathMiddleware(_ => { invoked = true; return Task.CompletedTask; });
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        context.Request.QueryString = new QueryString("?test=1");

        await middleware.InvokeAsync(context);

        invoked.Should().BeFalse();
        context.Response.StatusCode.Should().Be(StatusCodes.Status307TemporaryRedirect);
        context.Response.Headers.Location.ToString().Should().Be(canonical + "?test=1");
        var jar = new CookieContainer();
        jar.Add(new Uri("https://example.test"), new Cookie("refreshToken", "value", TokenEndpointPaths.Root));
        jar.GetCookieHeader(new Uri("https://example.test" + canonical)).Should().Contain("refreshToken=value");
    }

    [Theory]
    [InlineData("/api/tokens")]
    [InlineData("/api/tokens/native")]
    [InlineData("/api/tokens-other")]
    [InlineData("/api/Users/me")]
    public async Task CanonicalOrUnrelatedPath_ContinuesWithoutRedirect(string path)
    {
        var invoked = false;
        var middleware = new CanonicalTokenPathMiddleware(_ => { invoked = true; return Task.CompletedTask; });
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        await middleware.InvokeAsync(context);
        invoked.Should().BeTrue();
        context.Response.Headers.Location.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Refresh_UsesPersistedExpiryForReplayedBrowserAndNativeToken(bool native)
    {
        var expiry = DateTime.UtcNow.AddDays(2);
        var bus = new Mock<Wolverine.IMessageBus>();
        bus.Setup(b => b.InvokeAsync<Response<RefreshTokenResponse>>(It.IsAny<object>(), default, null))
            .ReturnsAsync(Response<RefreshTokenResponse>.Success(new("access", "same-refresh", DateTime.UtcNow.AddMinutes(15), expiry)));
        var controller = new TokensController(bus.Object, Mock.Of<IUserContext>())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.Request.Headers.Cookie = "refreshToken=old";

        if (native)
        {
            var result = (OkObjectResult)await controller.RefreshNative(new("old"));
            var response = (Response<NativeTokenResponse>)result.Value!;
            response.Data.RefreshTokenExpiresAt.Should().Be(expiry);
            response.Data.RefreshToken.Should().Be("same-refresh");
            controller.Response.Headers.SetCookie.Should().BeEmpty();
        }
        else
        {
            (await controller.Refresh()).Should().BeOfType<OkObjectResult>();
            var cookie = Microsoft.Net.Http.Headers.SetCookieHeaderValue.Parse(controller.Response.Headers.SetCookie.Single());
            cookie.Path.ToString().Should().Be(TokenEndpointPaths.Root);
            cookie.Expires!.Value.UtcDateTime.Should().BeCloseTo(expiry, TimeSpan.FromSeconds(1));
            cookie.Secure.Should().BeTrue();
            cookie.HttpOnly.Should().BeTrue();
        }
    }
}
