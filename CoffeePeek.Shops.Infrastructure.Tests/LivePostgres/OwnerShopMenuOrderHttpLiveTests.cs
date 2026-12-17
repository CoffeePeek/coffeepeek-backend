using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoffeePeek.Contract.Dtos.Menu;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Domain.Interfaces.Infrastructure;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Options;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shared.Persistence.Cache.Redis;
using CoffeePeek.Shared.Persistence.Data;
using CoffeePeek.Shops.Application.Features.Admin.Menu;
using CoffeePeek.Shops.Application.Features.CoffeeShop.ShopProfile;
using CoffeePeek.Shops.Application.Services;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.MenuAggregate;
using CoffeePeek.Shops.Infrastructure.Consumers;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Repositories;
using CoffeePeek.ShopsService;
using CoffeePeek.ShopsService.Controllers;
using CoffeePeek.Testing;
using JasperFx.CodeGeneration;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Wolverine.Postgresql;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class OwnerShopMenuOrderHttpLiveTests : IClassFixture<ShopsLiveDatabase>
{
    private const string Secret = "owner-menu-order-test-only-gateway-secret";
    private readonly ShopsLiveDatabase fixture;

    public OwnerShopMenuOrderHttpLiveTests(ShopsLiveDatabase fixture)
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        this.fixture = fixture;
    }

    [Fact]
    public async Task OwnerCanOrderPresentDrinksViaHttp_WithoutChangingPrice_AndStaleOrInvalidWritesDoNotCommit()
    {
        var ct = TestContext.Current.CancellationToken;
        var owner = Guid.NewGuid();
        var city = new City("Menu order " + Guid.NewGuid().ToString("N"));
        var shop = ShopsLiveDatabase.NewShop("Owner menu order", city.Id);
        shop.AssignOwner(owner);
        var newShop = ShopsLiveDatabase.NewShop("New shop without a menu", city.Id);
        Guid espressoId, latteId, cappuccinoId;
        await using (var seed = fixture.Context())
        {
            Assert.False(seed.Database.HasPendingModelChanges());
            var definitions = await seed.CoffeeDrinkDefinitions.Where(x => x.IsActive &&
                (x.Slug == "espresso" || x.Slug == "latte" || x.Slug == "cappuccino")).ToDictionaryAsync(x => x.Slug, ct);
            espressoId = definitions["espresso"].Id;
            latteId = definitions["latte"].Id;
            cappuccinoId = definitions["cappuccino"].Id;
            var menu = ShopMenu.Create(shop.Id);
            menu.ApplyManualItems([new(espressoId, MenuItemAvailability.Present, 5m),
                new(latteId, MenuItemAvailability.Present, 7m)], owner);
            seed.Cities.Add(city);
            seed.Shops.AddRange(shop, newShop);
            seed.ShopMenus.Add(menu);
            await seed.SaveChangesAsync(ct);
        }

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(OwnerShopMenuController).Assembly.GetName().Name,
            EnvironmentName = "Testing"
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["GatewayAuth:SecretKey"] = Secret });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddPresentation(builder.Configuration);
        builder.Services.AddScoped(_ => fixture.Context());
        builder.Services.AddScoped<ICoffeeShopRepository, CoffeeShopRepository>();
        builder.Services.AddScoped<IShopMenuRepository, ShopMenuRepository>();
        builder.Services.AddScoped<IQueryCoffeeDrinkRepository, QueryCoffeeDrinkRepository>();
        builder.Services.AddScoped<IQueryShopMenuRepository, QueryShopMenuRepository>();
        builder.Services.AddScoped<IApplyShopMenuService, ApplyShopMenuService>();
        builder.Services.AddScoped<IShopPriceRangeWriter, ShopPriceRangeWriter>();
        builder.Services.AddScoped<IUnitOfWork, UnitOfWork<ShopsDbContext>>();
        builder.Services.AddSingleton(Mock.Of<IStrictCacheInvalidator>());
        builder.Services.AddSingleton<IOptions<MediaPublicUrlOptions>>(Options.Create(new MediaPublicUrlOptions
        {
            PublicEndpoint = "https://media.example.test",
            ShopBucketName = "shops"
        }));
        builder.Host.UseWolverine(options =>
        {
            options.ApplicationAssembly = typeof(OwnerShopMenuOrderHttpLiveTests).Assembly;
            options.Discovery.DisableConventionalDiscovery();
            options.Discovery.IncludeType(typeof(GetAdminShopMenuHandler));
            options.Discovery.IncludeType(typeof(UpdateAdminShopMenuHandler));
            options.Discovery.IncludeType(typeof(ShopProfileCacheInvalidationRequestedHandler));
            options.UseRuntimeCompilation();
            options.PersistMessagesWithPostgresql(fixture.ConnectionString);
            options.CodeGeneration.TypeLoadMode = TypeLoadMode.Auto;
            options.CodeGeneration.AlwaysUseServiceLocationFor(typeof(ShopsDbContext));
            options.UseEntityFrameworkCoreTransactions();
            options.Policies.AutoApplyTransactions();
        });

        await using var app = builder.Build();
        app.UseExceptionHandler();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync(ct);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        var route = $"/api/owner/coffee-shops/{shop.Id}/menu";

        async Task<HttpResponseMessage> ReadAdminMenu(Guid target, string role = RoleConsts.Admin)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/admin/shops/{target}/menu");
            request.AddGatewayAuthHeader(Secret);
            request.Headers.Add(GatewayHeaderConsts.XUserId, owner.ToString());
            request.Headers.Add(GatewayHeaderConsts.XUserRole, role);
            return await client.SendAsync(request, ct);
        }

        using var emptyRead = await ReadAdminMenu(newShop.Id);
        Assert.Equal(HttpStatusCode.OK, emptyRead.StatusCode);
        using var emptyDoc = JsonDocument.Parse(await emptyRead.Content.ReadAsStringAsync(ct));
        var emptyMenu = emptyDoc.RootElement.GetProperty("data").GetProperty("menu");
        Assert.Equal(0, emptyMenu.GetProperty("inputRevision").GetInt64());
        Assert.Empty(emptyMenu.GetProperty("photos").EnumerateArray());
        Assert.Contains(emptyMenu.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("slug").GetString() == "espresso");

        using var missingRead = await ReadAdminMenu(Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, missingRead.StatusCode);
        using var unauthorizedRead = await ReadAdminMenu(newShop.Id, RoleConsts.User);
        Assert.Equal(HttpStatusCode.Forbidden, unauthorizedRead.StatusCode);

        HttpRequestMessage Request(HttpMethod method, Guid user, int? revision = null, object? body = null)
        {
            var request = new HttpRequestMessage(method, route);
            request.AddGatewayAuthHeader(Secret);
            request.Headers.Add(GatewayHeaderConsts.XUserId, user.ToString());
            request.Headers.Add(GatewayHeaderConsts.XUserRole, "User");
            if (revision is { } value) request.Headers.IfMatch.ParseAdd($"\"{value}\"");
            if (body is not null) request.Content = JsonContent.Create(body);
            return request;
        }

        async Task<HttpStatusCode> Put(Guid user, int? revision, object body)
        {
            using var request = Request(HttpMethod.Put, user, revision, body);
            using var response = await client.SendAsync(request, ct);
            return response.StatusCode;
        }

        var order = new { orderedSlugs = new[] { "latte", "espresso" } };
        Assert.Equal(HttpStatusCode.PreconditionRequired, await Put(owner, null, order));
        Assert.Equal(HttpStatusCode.NotFound, await Put(Guid.NewGuid(), 1, order));
        Assert.Equal(HttpStatusCode.OK, await Put(owner, 1, order));
        Assert.Equal(HttpStatusCode.Conflict, await Put(owner, 1, order));
        Assert.Equal(HttpStatusCode.BadRequest, await Put(owner, 2, new { orderedSlugs = new[] { "latte", "espresso", "other" } }));
        Assert.Equal(HttpStatusCode.BadRequest, await Put(owner, 2, new { orderedSlugs = new[] { "latte", "latte" } }));
        Assert.Equal(HttpStatusCode.BadRequest, await Put(owner, 2, new
        {
            orderedSlugs = new[] { "espresso" },
            items = new[] { new { slug = "latte", availability = "Present", price = 42m } }
        }));

        using var read = Request(HttpMethod.Get, owner);
        using var readResponse = await client.SendAsync(read, ct);
        readResponse.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await readResponse.Content.ReadAsStringAsync(ct));
        var ownMenu = doc.RootElement.GetProperty("data").GetProperty("menu");
        Assert.Equal(2, ownMenu.GetProperty("inputRevision").GetInt64());
        Assert.Equal("latte", ownMenu.GetProperty("items")[0].GetProperty("slug").GetString());
        Assert.Equal("espresso", ownMenu.GetProperty("items")[1].GetProperty("slug").GetString());

        Assert.Equal(HttpStatusCode.OK, await Put(owner, 2, new
        {
            orderedSlugs = new[] { "cappuccino", "latte", "espresso" },
            items = new[] { new { slug = "cappuccino", availability = "Present", price = 8m } }
        }));

        await using var verify = fixture.Context();
        Assert.False(await verify.ShopMenus.AnyAsync(x => x.CoffeeShopId == newShop.Id, ct));
        var saved = await verify.ShopMenus.AsNoTracking().Include(x => x.Items)
            .SingleAsync(x => x.CoffeeShopId == shop.Id, ct);
        Assert.Equal(3, saved.InputRevision);
        Assert.Equal(new[] { cappuccinoId, latteId, espressoId }, saved.OrderedDrinkIds);
        Assert.Equal(8m, saved.Items.Single(x => x.DrinkDefinitionId == cappuccinoId).Price);
        Assert.Equal(7m, saved.Items.Single(x => x.DrinkDefinitionId == latteId).Price);
        Assert.Equal(5m, saved.Items.Single(x => x.DrinkDefinitionId == espressoId).Price);
        await app.StopAsync(ct);
    }
}
