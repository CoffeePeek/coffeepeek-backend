using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Account.Application.Features.Auth.AppleLogin;
using CoffeePeek.Account.Application.Features.Auth.Login;
using CoffeePeek.Account.Application.Features.Auth.OAuthLogin;
using CoffeePeek.Account.Application.Features.Auth.RefreshToken;
using CoffeePeek.AccountService.Controllers;
using CoffeePeek.AccountService.Routing;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Kernel.Response;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using Wolverine;

namespace CoffeePeek.Account.Infrastructure.Tests;

public sealed class TokenPathGatewayHttpTests
{
    [Theory]
    [InlineData("POST", "/api/Tokens", "password")]
    [InlineData("POST", "/api/tokens", "password")]
    [InlineData("POST", "/api/Tokens/native", "native-password")]
    [InlineData("POST", "/api/tokens/native", "native-password")]
    [InlineData("PUT", "/api/Tokens/native", "refresh")]
    [InlineData("PUT", "/api/tokens/native", "refresh")]
    [InlineData("POST", "/api/Tokens/google/login", "google")]
    [InlineData("POST", "/api/tokens/google/login", "google")]
    [InlineData("POST", "/api/Tokens/apple/challenge", "apple-challenge")]
    [InlineData("POST", "/api/tokens/apple/challenge", "apple-challenge")]
    [InlineData("POST", "/api/Tokens/apple/login", "apple")]
    [InlineData("POST", "/api/tokens/apple/login", "apple")]
    [InlineData("POST", "/api/Tokens/apple/native", "apple")]
    [InlineData("POST", "/api/tokens/apple/native", "apple")]
    public async Task MobileTokenOperation_ThroughGateway_SucceedsWithoutFollowingRedirects(
        string method, string path, string operation)
    {
        var ct = TestContext.Current.CancellationToken;
        var bus = new Mock<IMessageBus>();
        var expires = DateTime.UtcNow.AddDays(2);
        var accessExpires = DateTime.UtcNow.AddMinutes(15);
        var challenge = new AppleLoginChallenge(Guid.NewGuid(), "test-nonce", DateTimeOffset.UtcNow.AddMinutes(5));
        var challenges = new Mock<IAppleLoginChallengeStore>();
        challenges.Setup(x => x.CreateAsync(It.IsAny<CancellationToken>())).ReturnsAsync(challenge);
        bus.Setup(x => x.InvokeAsync<Response<LoginResponse>>(It.IsAny<object>(), It.IsAny<CancellationToken>(), null))
            .ReturnsAsync(Response<LoginResponse>.Success(new("access", "refresh", accessExpires, expires)));
        bus.Setup(x => x.InvokeAsync<Response<GoogleLoginResponse>>(It.IsAny<object>(), It.IsAny<CancellationToken>(), null))
            .ReturnsAsync(Response<GoogleLoginResponse>.Success(new("access", "refresh", accessExpires,
                new GoogleLoginUser { Email = "user@example.com", Username = "user", AvatarUrl = "" }, expires)));
        bus.Setup(x => x.InvokeAsync<Response<AppleLoginResponse>>(It.IsAny<object>(), It.IsAny<CancellationToken>(), null))
            .ReturnsAsync(Response<AppleLoginResponse>.Success(new("access", "refresh", accessExpires, expires)));
        bus.Setup(x => x.InvokeAsync<Response<RefreshTokenResponse>>(
                It.Is<object>(m => m is RefreshTokenCommand && ((RefreshTokenCommand)m).RefreshToken == "original"),
                default, null))
            .ReturnsAsync(Response<RefreshTokenResponse>.Success(new("access", "replacement", DateTime.UtcNow.AddMinutes(15), expires)));
        var accountBuilder = Host();
        accountBuilder.Services.AddSingleton(bus.Object);
        accountBuilder.Services.AddSingleton(Mock.Of<IUserContext>());
        accountBuilder.Services.AddSingleton(challenges.Object);
        accountBuilder.Services.AddAuthorization();
        accountBuilder.Services.AddControllers().AddApplicationPart(typeof(TokensController).Assembly);
        await using var account = accountBuilder.Build();
        account.UseAuthorization();
        account.MapControllers();
        await account.StartAsync(ct);

        var gatewayBuilder = Host();
        gatewayBuilder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ReverseProxy:Routes:tokens:ClusterId"] = "account",
            ["ReverseProxy:Routes:tokens:Match:Path"] = TokenEndpointPaths.Root + "/{**remainder}",
            ["ReverseProxy:Clusters:account:Destinations:account:Address"] = account.Urls.Single()
        });
        gatewayBuilder.Services.AddReverseProxy().LoadFromConfig(gatewayBuilder.Configuration.GetSection("ReverseProxy"));
        await using var gateway = gatewayBuilder.Build();
        gateway.MapReverseProxy();
        await gateway.StartAsync(ct);
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            BaseAddress = new Uri(gateway.Urls.Single())
        };

        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        request.Content = operation switch
        {
            "password" or "native-password" => JsonContent.Create(new { email = "user@example.com", password = "test-password" }),
            "refresh" => JsonContent.Create(new { refreshToken = "original" }),
            "google" => JsonContent.Create(new { idToken = "test-identity-token" }),
            "apple" => JsonContent.Create(new { challengeId = challenge.ChallengeId, idToken = "test-identity-token" }),
            _ => null
        };
        using var response = await client.SendAsync(request, ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.Location.Should().BeNull();
        response.RequestMessage!.RequestUri!.AbsolutePath.Should().Be(path);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        if (operation == "apple-challenge")
        {
            json.GetProperty("data").GetProperty("challengeId").GetGuid().Should().Be(challenge.ChallengeId);
            challenges.Verify(x => x.CreateAsync(It.IsAny<CancellationToken>()), Times.Once);
            bus.Invocations.Should().BeEmpty();
        }
        else
        {
            json.GetProperty("data").GetProperty("accessToken").GetString().Should().Be("access");
            var command = bus.Invocations.Should().ContainSingle().Subject.Arguments[0];
            switch (operation)
            {
                case "password":
                case "native-password":
                    command.Should().BeOfType<LoginUserCommand>().Which.Password.Should().Be("test-password");
                    break;
                case "refresh":
                    command.Should().BeOfType<RefreshTokenCommand>().Which.RefreshToken.Should().Be("original");
                    break;
                case "google":
                    command.Should().BeOfType<GoogleLoginCommand>();
                    break;
                case "apple":
                    command.Should().BeOfType<AppleLoginCommand>().Which.ChallengeId.Should().Be(challenge.ChallengeId);
                    break;
            }
        }
        await gateway.StopAsync(ct);
        await account.StopAsync(ct);
    }

    private static WebApplicationBuilder Host()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Testing",
            ApplicationName = typeof(TokensController).Assembly.FullName
        });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        return builder;
    }
}
