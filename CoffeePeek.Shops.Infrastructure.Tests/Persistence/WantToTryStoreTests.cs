using CoffeePeek.Shops.Application.Features.Discovery;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.DiscoveryAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Discovery;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Infrastructure.Tests.Persistence;

public sealed class WantToTryStoreTests : IAsyncDisposable
{
    private readonly ShopsDbContext db = new(new DbContextOptionsBuilder<ShopsDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Guid owner = Guid.NewGuid();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private WantToTryStore Store => new(db);

    public ValueTask DisposeAsync() => db.DisposeAsync();

    [Fact]
    public async Task AddAndRemove_AreIdempotent_AndIsolatedByUser()
    {
        await AddShopAsync("first");
        var other = Guid.NewGuid();
        await Store.SetAsync(owner, "first", true, Ct);
        await Store.SetAsync(owner, "first", true, Ct);
        await Store.SetAsync(other, "first", false, Ct);

        var item = Assert.Single(await Store.ListAsync(owner, Ct));
        Assert.Equal(("coffee_shop", "first", "/coffee-shops/first"), (item.Kind, item.Address!.Slug, item.Address.CanonicalPath));
        Assert.Equal((1, 0), (await Store.CountAsync(owner, Ct), await Store.CountAsync(other, Ct)));

        await Store.SetAsync(owner, "first", false, Ct);
        await Store.SetAsync(owner, "first", false, Ct);
        Assert.Empty(await Store.ListAsync(owner, Ct));
        Assert.Equal(0, await Store.CountAsync(owner, Ct));
    }

    [Fact]
    public async Task ListDoesNotTouchFavoritesOrCollections()
    {
        var shop = await AddShopAsync("first");
        await AddShopAsync("second");
        await new DiscoveryFavoritesStore(db).SetAsync(owner, "coffee_shop", "first", true, Ct);

        await Store.SetAsync(owner, "first", true, Ct);
        await Store.SetAsync(owner, "second", true, Ct);
        await Store.SetAsync(owner, "first", false, Ct);

        Assert.Equal(shop.Id, Assert.Single(await db.DiscoveryFavorites.ToArrayAsync(Ct)).EntityId);
        Assert.Equal(shop.Id, Assert.Single((await db.SavedCollections.Include(c => c.Items).SingleAsync(Ct)).Items).EntityId);
        await new DiscoveryFavoritesStore(db).SetAsync(owner, "coffee_shop", "first", false, Ct);
        Assert.Equal("second", Assert.Single(await Store.ListAsync(owner, Ct)).Address!.Slug);
    }

    [Fact]
    public async Task ListIsNewestFirst_AndCountMatchesItWhenShopsLeaveTheCatalogue()
    {
        var (older, newer) = (await AddShopAsync("older"), await AddShopAsync("newer"));
        db.WantToTryShops.AddRange(new WantToTryShop(owner, older.Id, DateTime.UtcNow.AddDays(-1)), new WantToTryShop(owner, newer.Id));
        await db.SaveChangesAsync(Ct);
        Assert.Equal(["newer", "older"], (await Store.ListAsync(owner, Ct)).Select(i => i.Address!.Slug));

        newer.SetHidden(true); older.SetStatus(CoffeeShopStatus.PermanentlyClosed);
        await db.SaveChangesAsync(Ct);
        Assert.Empty(await Store.ListAsync(owner, Ct));
        Assert.Equal(0, await Store.CountAsync(owner, Ct));

        await AssertRejectedAsync("newer", 404);
        await Store.SetAsync(owner, "newer", false, Ct);
        Assert.Equal(older.Id, Assert.Single(await db.WantToTryShops.ToArrayAsync(Ct)).ShopId);
    }

    [Theory]
    [InlineData("missing", 404)]
    [InlineData("Not Valid", 400)]
    public Task UnknownOrMalformedSlug_IsRejected(string slug, int status) => AssertRejectedAsync(slug, status);

    [Fact]
    public async Task DeleteForOwner_IsRepeatableAndKeepsOtherPeople()
    {
        var shop = await AddShopAsync("first");
        var other = Guid.NewGuid();
        db.WantToTryShops.AddRange(new WantToTryShop(owner, shop.Id), new WantToTryShop(other, shop.Id));
        await db.SaveChangesAsync(Ct);

        await Store.DeleteForOwnerAsync(owner, Ct);
        await Store.DeleteForOwnerAsync(owner, Ct);

        Assert.Equal(other, Assert.Single(await db.WantToTryShops.ToArrayAsync(Ct)).UserId);
    }

    private async Task AssertRejectedAsync(string slug, int status)
    {
        var error = await Assert.ThrowsAsync<DiscoveryException>(() => Store.SetAsync(owner, slug, true, Ct));
        Assert.Equal(status, error.StatusCode);
    }

    private async Task<CoffeeShop> AddShopAsync(string slug)
    {
        var shop = new CoffeeShop(null, slug, null, PriceRange.Moderate, Guid.NewGuid());
        shop.SetPublicSlug(slug);
        db.Shops.Add(shop);
        await db.SaveChangesAsync(Ct);
        return shop;
    }
}
