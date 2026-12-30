using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CoffeePeek.Gateway.Extensions;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shops.Application.Abstractions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Infrastructure.Loyalty;
using CoffeePeek.Shops.Persistance.Modules;
using CoffeePeek.ShopsService;
using CoffeePeek.ShopsService.Controllers;
using JasperFx.CodeGeneration;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Wolverine;
using Yarp.ReverseProxy.Configuration;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

// Private fixture: no production service names, config, network destinations or users.
internal sealed class LoyaltyFixtureHost(WebApplication shops, WebApplication gateway, string jwtSecret) : IAsyncDisposable
{
    private const string Issuer = "coffeepeek-local-loyalty-fixture";
    public Uri GatewayAddress { get; } = new(gateway.Urls.Single());

    public static async Task<LoyaltyFixtureHost> StartAsync(ShopsLiveDatabase database, TimeProvider clock,
        IReadOnlySet<Guid> identities, CancellationToken ct)
    {
        var authSecret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var signer = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var shopsBuilder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Testing",
            ApplicationName = typeof(LoyaltyOrdersController).Assembly.GetName().Name
        });
        shopsBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        shopsBuilder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["GatewayAuth:SecretKey"] = authSecret,
            ["Loyalty:PresentationKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        });
        shopsBuilder.Services.AddPresentation(shopsBuilder.Configuration);
        shopsBuilder.Services.AddScoped(_ => database.Context(false));
        shopsBuilder.Services.AddSingleton(clock);
        shopsBuilder.Services.AddLoyaltyModule();
        shopsBuilder.Services.AddSingleton<IDataProtectionProvider, EphemeralDataProtectionProvider>();
        shopsBuilder.Services.AddSingleton<ILoyaltyPageCodec, LoyaltyPageCodec>();
        shopsBuilder.Services.AddSingleton<ILoyaltyInvitationTokens, LoyaltyInvitationTokens>();
        shopsBuilder.Services.AddSingleton<ILoyaltyPresentationTokens, LoyaltyPresentationTokens>();
        shopsBuilder.Services.AddSingleton<ILoyaltyVisitCodes, LoyaltyVisitCodes>();
        shopsBuilder.Services.AddSingleton<IUserExistenceLookup>(new SyntheticIdentities(identities));
        shopsBuilder.Services.AddSingleton<IProfileAddressLookup>(new LoyaltyProfiles(identities));
        shopsBuilder.Host.UseWolverine(options =>
        {
            options.ApplicationAssembly = typeof(LoyaltyOrdersController).Assembly;
            options.Discovery.DisableConventionalDiscovery();
            foreach (var type in new[] { typeof(LoyaltyProgramHandler), typeof(LoyaltyAccessHandler),
                         typeof(LoyaltyPresentationHandler), typeof(LoyaltyOrderHandler), typeof(LoyaltyVisitHandler),
                         typeof(LoyaltyBaristaHandler) })
                options.Discovery.IncludeType(type);
            options.CodeGeneration.TypeLoadMode = TypeLoadMode.Static;
        });
        var shops = shopsBuilder.Build();
        WebApplication? gateway = null;
        try
        {
            shops.UseExceptionHandler();
            shops.UseAuthentication();
            shops.UseAuthorization();
            shops.MapControllers();
            await shops.StartAsync(ct);

            var gatewayBuilder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
            gatewayBuilder.WebHost.UseUrls("http://127.0.0.1:0");
            gatewayBuilder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["JWTOptions:SecretKey"] = signer, ["JWTOptions:Issuer"] = Issuer,
                ["JWTOptions:Audience"] = Issuer, ["JWTOptions:AccessTokenLifetimeMinutes"] = "15",
                ["JWTOptions:RefreshTokenLifetimeDays"] = "1", ["GatewayAuth:SecretKey"] = authSecret
            });
            gatewayBuilder.Services.AddSingleton<IRevokedUserStore>(new SyntheticIdentities(identities));
            gatewayBuilder.Services.AddGatewayAuth(gatewayBuilder.Environment, gatewayBuilder.Configuration);
            var route = ReadConfiguredOrdersRoute();
            gatewayBuilder.Services.AddReverseProxy().LoadFromMemory([route],
                [new ClusterConfig { ClusterId = route.ClusterId, Destinations = new Dictionary<string, DestinationConfig>
                    { ["fixture"] = new() { Address = shops.Urls.Single() } } }])
                .AddTransforms<ClaimsToHeadersTransformProvider>();
            gateway = gatewayBuilder.Build();
            gateway.UseAuthentication();
            gateway.UseAuthorization();
            gateway.MapReverseProxy();
            await gateway.StartAsync(ct);
            return new(shops, gateway, signer);
        }
        catch
        {
            if (gateway is not null) await gateway.DisposeAsync();
            await shops.DisposeAsync();
            throw;
        }
    }

    private static RouteConfig ReadConfiguredOrdersRoute()
    {
        // Use the checked-in private path and policy; never load configured destinations.
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "LoyaltyFixtures/gateway.routes.json")));
        var route = document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes").GetProperty("shops-loyalty-route");
        return new()
        {
            RouteId = "shops-loyalty-route",
            ClusterId = route.GetProperty("ClusterId").GetString(),
            AuthorizationPolicy = route.GetProperty("AuthorizationPolicy").GetString(),
            Match = new RouteMatch { Path = route.GetProperty("Match").GetProperty("Path").GetString() }
        };
    }

    public string Token(Guid identity) => new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
        Issuer, Issuer, [new Claim("sub", identity.ToString()), new Claim(ClaimTypes.Role, "User")],
        DateTime.UtcNow.AddSeconds(-5), DateTime.UtcNow.AddMinutes(15),
        new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret)), SecurityAlgorithms.HmacSha256)));

    public HttpClient Client(Guid? identity = null, HttpMessageHandler? transport = null)
    {
        var client = transport is null ? new HttpClient() : new HttpClient(transport);
        client.BaseAddress = GatewayAddress;
        if (identity is { } actor) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(actor));
        return client;
    }

    public static async Task<JsonElement> DataAsync(HttpClient client, string path, object? body, CancellationToken ct)
    {
        using var response = body is null ? await client.GetAsync(path, ct) : await client.PostAsJsonAsync(path, body, ct);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"Unexpected {response.StatusCode} on fixture route {path}.");
        Assert.True(json.GetProperty("isSuccess").GetBoolean());
        return json.GetProperty("data");
    }

    public async ValueTask DisposeAsync()
    {
        await gateway.StopAsync();
        await gateway.DisposeAsync();
        await shops.StopAsync();
        await shops.DisposeAsync();
    }

    private sealed class SyntheticIdentities(IReadOnlySet<Guid> allowed) : IRevokedUserStore, IUserExistenceLookup
    {
        public Task<bool> ExistsAsync(Guid userId, CancellationToken cancellationToken) => Task.FromResult(allowed.Contains(userId));
        public Task<bool> IsRevokedAsync(Guid userId, DateTimeOffset? issuedAt, CancellationToken cancellationToken = default) =>
            Task.FromResult(!allowed.Contains(userId));
        public Task<bool> RevokeAsync(Guid userId, TimeSpan ttl, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
