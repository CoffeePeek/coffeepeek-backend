using System.Net;
using CoffeePeek.Account.Application.Features.Auth.RefreshToken;
using CoffeePeek.AccountService.Controllers;
using CoffeePeek.AccountService.Controllers.Contracts;
using CoffeePeek.AccountService.Cookies;
using CoffeePeek.AccountService.Routing;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Kernel.Response;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;

namespace CoffeePeek.Account.Infrastructure.Tests;

public sealed class TokenRefreshControllerTests
{
    [Theory]
    [InlineData("/api/tokens")]
    [InlineData("/api/Tokens")]
    [InlineData("/api/tokens/google/login")]
    [InlineData("/api/Tokens/native")]
    public void RefreshCookie_IsAvailableAtBothSupportedPathsWithoutRedirects(string path)
    {
        var context = new DefaultHttpContext();
        RefreshTokenCookies.Append(context.Response, "value", DateTime.UtcNow.AddDays(1));
        var jar = new CookieContainer();
        foreach (var header in context.Response.Headers.SetCookie)
            jar.SetCookies(new Uri("https://example.test"), header!);

        context.Response.StatusCode.Should().Be(StatusCodes.Status200OK);
        context.Response.Headers.Location.Should().BeEmpty();
        context.Response.Headers.SetCookie.Should().HaveCount(2);
        jar.GetCookieHeader(new Uri("https://example.test" + path)).Should().Be("refreshToken=value");
        jar.GetCookieHeader(new Uri("https://example.test/api/users/me")).Should().BeEmpty();
    }

    [Fact]
    public void CookieDeletion_RemovesBothAliasesSoAnotherCasingCannotRestoreTheSession()
    {
        var login = new DefaultHttpContext();
        RefreshTokenCookies.Append(login.Response, "old-value", DateTime.UtcNow.AddDays(1));
        var jar = new CookieContainer();
        foreach (var header in login.Response.Headers.SetCookie)
            jar.SetCookies(new Uri("https://example.test"), header!);
        var logout = new DefaultHttpContext();

        RefreshTokenCookies.Delete(logout.Response);

        logout.Response.Headers.SetCookie.Should().HaveCount(2);
        foreach (var header in logout.Response.Headers.SetCookie)
            jar.SetCookies(new Uri("https://example.test"), header!);
        jar.GetCookieHeader(new Uri("https://example.test/api/tokens")).Should().BeEmpty();
        jar.GetCookieHeader(new Uri("https://example.test/api/Tokens")).Should().BeEmpty();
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
            var cookies = controller.Response.Headers.SetCookie
                .Select(c => Microsoft.Net.Http.Headers.SetCookieHeaderValue.Parse(c!)).ToArray();
            cookies.Select(c => c.Path.ToString()).Should().BeEquivalentTo(TokenEndpointPaths.Root, TokenEndpointPaths.LegacyRoot);
            foreach (var cookie in cookies)
            {
                cookie.Expires!.Value.UtcDateTime.Should().BeCloseTo(expiry, TimeSpan.FromSeconds(1));
                cookie.Secure.Should().BeTrue();
                cookie.HttpOnly.Should().BeTrue();
            }
        }
    }
}
