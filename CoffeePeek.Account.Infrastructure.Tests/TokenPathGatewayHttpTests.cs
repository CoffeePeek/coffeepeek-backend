using System.Net.Http.Json;
using CoffeePeek.Account.Application.Features.Auth.RefreshToken;
using CoffeePeek.AccountService.Controllers;
using CoffeePeek.AccountService.Routing;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Options;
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
    [Fact]
    public async Task UppercaseNativeRefresh_ThroughGateway_PreservesPutBodyAndReachesHandlerOnce()
    {
        var ct = TestContext.Current.CancellationToken;
        var bus = new Mock<IMessageBus>();
        var expires = DateTime.UtcNow.AddDays(2);
        bus.Setup(x => x.InvokeAsync<Response<RefreshTokenResponse>>(
                It.Is<object>(m => m is RefreshTokenCommand && ((RefreshTokenCommand)m).RefreshToken == "original"),
                default, null))
            .ReturnsAsync(Response<RefreshTokenResponse>.Success(new("access", "replacement", DateTime.UtcNow.AddMinutes(15), expires)));
        var accountBuilder = Host();
        accountBuilder.Services.AddSingleton(bus.Object);
        accountBuilder.Services.AddSingleton(Mock.Of<IUserContext>());
        accountBuilder.Services.Configure<JWTOptions>(o => o.RefreshTokenLifetimeDays = 30);
        accountBuilder.Services.AddAuthorization();
        accountBuilder.Services.AddControllers().AddApplicationPart(typeof(TokensController).Assembly);
        await using var account = accountBuilder.Build();
        account.UseMiddleware<CanonicalTokenPathMiddleware>();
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
        using var client = new HttpClient { BaseAddress = new Uri(gateway.Urls.Single()) };

        using var response = await client.PutAsJsonAsync("/api/Tokens/native", new { refreshToken = "original" }, ct);

        response.EnsureSuccessStatusCode();
        response.RequestMessage!.RequestUri!.AbsolutePath.Should().Be("/api/tokens/native");
        bus.Verify(x => x.InvokeAsync<Response<RefreshTokenResponse>>(It.IsAny<object>(), default, null), Times.Once);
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
