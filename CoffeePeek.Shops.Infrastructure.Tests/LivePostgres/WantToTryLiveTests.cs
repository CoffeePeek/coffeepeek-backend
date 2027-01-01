using CoffeePeek.Contract.Dtos.CheckIns;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Drinks;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shared.Persistence.Data;
using CoffeePeek.Shops.Application.Abstractions;
using CoffeePeek.Shops.Application.Features.CheckIn;
using CoffeePeek.Shops.Application.Features.Discovery;
using CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.DiscoveryAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Discovery;
using CoffeePeek.Shops.Persistance.Repositories;
using CoffeePeek.Testing;
using JasperFx;
using JasperFx.CodeGeneration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Wolverine.Postgresql;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class WantToTryLiveTests : IClassFixture<ShopsLiveDatabase>
{
    private readonly ShopsLiveDatabase fixture;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public WantToTryLiveTests(ShopsLiveDatabase fixture)
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        this.fixture = fixture;
    }

    [Fact]
    public async Task ParallelRequests_KeepOneRow_CountIt_AndFollowTheShop()
    {
        var owner = Guid.NewGuid();
        var slug = "want-" + Guid.NewGuid().ToString("N")[..12];
        await using var db = fixture.Context(false);
        var city = new City(slug);
        var shop = ShopsLiveDatabase.NewShop(slug, city.Id);
        shop.SetPublicSlug(slug);
        db.AddRange(city, shop);
        await db.SaveChangesAsync(Ct);

        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => SetAsync(true)));
        Assert.Equal(1, await db.WantToTryShops.CountAsync(w => w.UserId == owner, Ct));
        Assert.Equal(1, await new WantToTryStore(db).CountAsync(owner, Ct));
        Assert.Equal(slug, Assert.Single(await new WantToTryStore(db).ListAsync(owner, Ct)).Address!.Slug);

        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => SetAsync(false)));
        Assert.Equal(0, await db.WantToTryShops.CountAsync(w => w.UserId == owner, Ct));

        await SetAsync(true);
        await db.Shops.Where(s => s.Id == shop.Id).ExecuteDeleteAsync(Ct);
        Assert.False(await db.WantToTryShops.AnyAsync(w => w.UserId == owner, Ct));

        async Task SetAsync(bool wanted)
        {
            await using var request = fixture.Context(false);
            await new WantToTryStore(request).SetAsync(owner, slug, wanted, Ct);
        }
    }

    [Fact]
    public async Task CreatedCheckIn_RemovesOnlyThatShopOfThatPerson_AndALaterMarkStays()
    {
        var (owner, other) = (Guid.NewGuid(), Guid.NewGuid());
        await using var db = fixture.Context(false);
        var city = new City("visited-" + Guid.NewGuid().ToString("N"));
        var visited = ShopsLiveDatabase.NewShop("visited", city.Id);
        var waiting = ShopsLiveDatabase.NewShop("waiting", city.Id);
        db.AddRange(city, visited, waiting);
        db.WantToTryShops.AddRange(new WantToTryShop(owner, visited.Id), new WantToTryShop(owner, waiting.Id), new WantToTryShop(other, visited.Id));
        await db.SaveChangesAsync(Ct);

        using var host = CheckInHost();
        await host.StartAsync(Ct);
        try
        {
            await host.Services.GetRequiredService<IMessageBus>().InvokeAsync<Response<UnifiedCheckInDto>>(new CreateUnifiedCheckInCommand(
                new(visited.Id, null, null, Contract.Enums.CheckInVisibility.Private, VisitedAt: DateTimeOffset.UtcNow), owner, "author"), Ct);
            for (var i = 0; i < 100 && await db.WantToTryShops.AnyAsync(w => w.UserId == owner && w.ShopId == visited.Id, Ct); i++)
                await Task.Delay(100, Ct);
        }
        finally { await host.StopAsync(CancellationToken.None); }

        Assert.Equal(waiting.Id, (await db.WantToTryShops.AsNoTracking().SingleAsync(w => w.UserId == owner, Ct)).ShopId);
        Assert.True(await db.WantToTryShops.AnyAsync(w => w.UserId == other, Ct));

        // A late or repeated message must not undo a mark made after the check-in.
        await new WantToTryStore(db).RemoveVisitedAsync(other, visited.Id, DateTime.UtcNow.AddHours(-1), Ct);
        Assert.True(await db.WantToTryShops.AnyAsync(w => w.UserId == other, Ct));
    }

    private IHost CheckInHost() => Host.CreateDefaultBuilder()
        .ConfigureServices(services =>
        {
            services.AddScoped(_ => fixture.Context(false));
            services.AddScoped<IUnitOfWork, UnitOfWork<ShopsDbContext>>();
            services.AddScoped<IQueryCheckInRepository, QueryCheckInRepository>();
            services.AddScoped<IWantToTryStore, WantToTryStore>();
            var shops = new Mock<IQueryCoffeeShopRepository>();
            shops.Setup(s => s.Exists(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
            shops.Setup(s => s.GetShopNamesByIdsAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
            services.AddSingleton(shops.Object);
            services.AddSingleton(Mock.Of<IDrinkCatalog>());
            services.AddSingleton(Mock.Of<IUploadedPhotoLookup>());
        })
        .UseWolverine(options =>
        {
            options.ApplicationAssembly = typeof(WantToTryLiveTests).Assembly;
            options.Discovery.DisableConventionalDiscovery();
            options.Discovery.IncludeType(typeof(CreateUnifiedCheckInHandler));
            options.Discovery.IncludeType(typeof(WantToTryShopVisitedHandler));
            options.UseRuntimeCompilation();
            options.CodeGeneration.TypeLoadMode = TypeLoadMode.Auto;
            foreach (var type in new[] { typeof(ShopsDbContext), typeof(IUnitOfWork), typeof(IQueryCheckInRepository), typeof(IWantToTryStore) })
                options.CodeGeneration.AlwaysUseServiceLocationFor(type);
            options.PersistMessagesWithPostgresql(fixture.ConnectionString, "wolverine");
            options.Policies.UseDurableLocalQueues();
            options.Durability.Mode = DurabilityMode.Solo;
            options.UseEntityFrameworkCoreTransactions();
            options.Policies.AutoApplyTransactions();
        })
        .Build();
}
