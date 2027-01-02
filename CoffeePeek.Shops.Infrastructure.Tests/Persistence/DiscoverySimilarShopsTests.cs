using CoffeePeek.Shared.Kernel.Options;
using CoffeePeek.Shops.Application.PublicAddresses;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.DiscoveryAggregate;
using CoffeePeek.Shops.Domain.Entities;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Discovery;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moq;
using PriceRange = CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate.PriceRange;

namespace CoffeePeek.Shops.Infrastructure.Tests.Persistence;

public sealed class DiscoverySimilarShopsTests
{
    private static readonly Guid Minsk = Guid.NewGuid();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static ShopsDbContext Database() => new(new DbContextOptionsBuilder<ShopsDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private static DiscoveryQueryStore Store(ShopsDbContext db) => new(db, Mock.Of<IPublicAddressService>(),
        Options.Create(new MediaPublicUrlOptions { PublicEndpoint = "https://media.example" }));

    private static CoffeeShop Shop(ShopsDbContext db, string name, string slug, Roaster? roaster = null, Guid? city = null,
        decimal latitude = 53.9m)
    {
        var shop = new CoffeeShop(null, name, null, PriceRange.Moderate, Guid.NewGuid());
        shop.SetPublicSlug(slug);
        shop.SetLocation(city ?? Minsk, "Street", latitude, 27.56m);
        shop.SetContact(null, null, null, null);
        if (roaster is not null) shop.SetRoasters([roaster]);
        db.Shops.Add(shop);
        return shop;
    }

    private static Roaster Roaster(ShopsDbContext db, string name)
    {
        var roaster = new Roaster(name); db.Roasters.Add(roaster);
        return roaster;
    }

    private static async Task<string[]?> SimilarAsync(ShopsDbContext db, string slug, Guid? user = null) =>
        (await Store(db).SimilarShopsAsync(slug, user, Ct))?.Items.Select(s => s.Address.Slug).ToArray();

    // Shared traits only say something in a catalogue where most shops lack them.
    private static void AddUnrelated(ShopsDbContext db)
    {
        for (var i = 0; i < 40; i++) Shop(db, $"Unrelated {i}", $"unrelated-{i}");
    }

    [Fact]
    public async Task ReturnsVisibleShopsOfTheSameCity_NearestFirstAmongEqualMatches()
    {
        await using var db = Database(); AddUnrelated(db);
        var roaster = Roaster(db, "River");
        Shop(db, "Source", "source", roaster);
        Shop(db, "Far", "far", roaster, latitude: 53.95m); Shop(db, "Near", "near", roaster, latitude: 53.901m);
        Shop(db, "Brest", "brest", roaster, city: Guid.NewGuid());
        Shop(db, "Hidden", "hidden", roaster).SetHidden(true);
        Shop(db, "Closed", "closed", roaster).SetStatus(CoffeeShopStatus.PermanentlyClosed);
        await db.SaveChangesAsync(Ct);

        var result = await Store(db).SimilarShopsAsync("source", null, Ct);

        Assert.Equal(new[] { "near", "far" }, result!.Items.Select(s => s.Address.Slug));
        Assert.InRange(result.Items[0].DistanceMeters!.Value, 105, 117);
        Assert.Null(result.Items[0].IsFavorite);
    }

    [Fact]
    public async Task ChainsTakeOnePlace_AndTheSourceChainNone()
    {
        await using var db = Database(); AddUnrelated(db);
        var roaster = Roaster(db, "Shared");
        Shop(db, "Varka", "varka-1", roaster); Shop(db, "varka ", "varka-2", roaster); Shop(db, "Varka Coffee", "varka-3", roaster);
        Shop(db, "Paragraph", "paragraph-1", roaster, latitude: 53.901m); Shop(db, "Paragraph Coffee", "paragraph-2", roaster, latitude: 53.92m);
        Shop(db, "Varkala", "varkala", roaster, latitude: 53.95m);
        await db.SaveChangesAsync(Ct);
        Assert.Equal(new[] { "paragraph-1", "varkala" }, await SimilarAsync(db, "varka-1"));
    }

    [Fact]
    public async Task CommonTraitsAloneAreNotSimilarity()
    {
        await using var db = Database();
        foreach (var i in Enumerable.Range(0, 10)) Shop(db, $"Wave {i}", $"wave-{i}").SetCoffeeWave(3);
        Shop(db, "Plain", "plain");
        await db.SaveChangesAsync(Ct);
        Assert.Empty((await SimilarAsync(db, "wave-0"))!);
        Assert.Empty((await SimilarAsync(db, "plain"))!);
    }

    [Fact]
    public async Task IsLimitedToSix_AndMarksFavoritesOfTheCaller()
    {
        await using var db = Database(); AddUnrelated(db);
        var roaster = Roaster(db, "River"); Shop(db, "Source", "source", roaster);
        var shops = Enumerable.Range(1, 8).Select(i => Shop(db, $"Match{i}", $"match-{i}", roaster)).ToArray();
        var user = Guid.NewGuid(); db.DiscoveryFavorites.Add(new(user, "coffee_shop", shops[0].Id));
        await db.SaveChangesAsync(Ct);
        var items = (await Store(db).SimilarShopsAsync("source", user, Ct))!.Items;
        Assert.Equal(6, items.Length);
        Assert.True(Assert.Single(items, s => s.Address.Slug == "match-1").IsFavorite);
        Assert.False(items[1].IsFavorite);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("hidden")]
    [InlineData("Not A Slug")]
    public async Task UnknownOrHiddenShopIsNull(string slug)
    {
        await using var db = Database();
        Shop(db, "Hidden", "hidden").SetHidden(true); await db.SaveChangesAsync(Ct);
        Assert.Null(await SimilarAsync(db, slug));
    }
}
