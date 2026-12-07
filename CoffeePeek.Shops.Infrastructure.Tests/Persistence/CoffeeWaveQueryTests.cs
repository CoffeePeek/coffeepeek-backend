using CoffeePeek.Shops.Domain.Aggregates.MenuAggregate;
using CoffeePeek.Contract.Dtos.Discovery;
using CoffeePeek.Shared.Kernel.Options;
using CoffeePeek.Shops.Application.Features.CoffeeShop.GetShopsInBounds;
using CoffeePeek.Shops.Application.Features.CoffeeShop.GetCoffeeShop;
using CoffeePeek.Shops.Application.Features.Menu;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Repositories;
using CoffeePeek.Shops.Persistance.Queries;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moq;
using static CoffeePeek.Shops.Infrastructure.Tests.Persistence.DiscoveryMapTestData;
namespace CoffeePeek.Shops.Infrastructure.Tests.Persistence;
public sealed class CoffeeWaveQueryTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    [Fact]
    public async Task FilterIsGlobalForAdminListDiscoveryListAndBothMaps_UnknownIsExcluded()
    {
        await using var db = new ShopsDbContext(new DbContextOptionsBuilder<ShopsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var city = NewCity(); db.Cities.Add(city);
        var all = Enumerable.Range(0, 27).Select(i =>
        {
            var shop = Shop(db, city, $"Cafe {i:D2}");
            shop.SetCoffeeWave(i < 4 ? null : i % 2 == 0 ? 2 : 3);
            return shop;
        }).ToArray();
        await db.SaveChangesAsync(Ct);
        var expected = all.Where(s => s.CoffeeWave == 3).OrderBy(s => s.Name).ToArray();
        var repo = new AdminCoffeeShopQueryRepository(db);
        var adminIds = new List<Guid>(); var discoverySlugs = new List<string>();
        var store = Store(db);
        for (var page = 1; page <= 4; page++)
        {
            var (items, total) = await repo.GetPagedAsync(page, 4, null, null, Ct,
                options: new() { CoffeeWave = 3, SortBy = "name", SortDirection = "asc" });
            Assert.Equal(expected.Length, total); Assert.All(items, s => Assert.Equal(3, s.CoffeeWave));
            adminIds.AddRange(items.Select(s => s.Id));
            var result = await store.SearchShopsAsync(new() { Page = page, PageSize = 4, Sort = "name_asc", Filters = new() { CoffeeWave = 3 } }, null, Ct);
            Assert.Equal(expected.Length, result.TotalItems); Assert.All(result.Items, s => Assert.Equal(3, s.CoffeeWave));
            discoverySlugs.AddRange(result.Items.Select(s => s.Address.Slug));
        }
        Assert.Equal(expected.Select(s => s.Id), adminIds);
        Assert.Equal(expected.Select(s => s.PublicSlug), discoverySlugs);
        var unfiltered = await store.SearchShopsAsync(new() { PageSize = 100, Filters = new() { CoffeeWave = null } }, null, Ct);
        Assert.Equal(27, unfiltered.TotalItems);
        Assert.Equal(4, unfiltered.Items.Count(s => s.CoffeeWave is null));
        var map = await store.MapShopsAsync(Request(new() { CoffeeWave = 3 }), null, Ct);
        Assert.Equal(expected.Select(s => s.Id).Order(), map.Shops.Select(s => s.Id).Order());
        Assert.All(map.Shops, s => Assert.Equal(3, s.CoffeeWave));
        var mapper = CoffeePeek.Shops.Application.Mapper.MapsterConfiguration.CreateMapper(new MediaPublicUrlOptions());
        var legacy = new CoffeeShopQueries(db, mapper, Mock.Of<IQueryCoffeeDrinkRepository>(), Mock.Of<IQueryShopMenuRepository>(),
            Options.Create(new MediaPublicUrlOptions()));
        var legacyMap = await legacy.GetMap(new(53.8m, 27.4m, 54m, 27.7m) { CoffeeWave = 3 }, new(), Ct);
        Assert.Equal(expected.Select(s => s.Id).Order(), legacyMap.Shops.Select(s => s.Id).Order());
        Assert.All(legacyMap.Shops, s => Assert.Equal(3, s.CoffeeWave));
        var clustered = await store.MapShopsAsync(Request(new() { CoffeeWave = 3 }, zoom: 5), null, Ct);
        Assert.Equal(expected.Length, clustered.Clusters!.Sum(c => c.Count));
    }
}
