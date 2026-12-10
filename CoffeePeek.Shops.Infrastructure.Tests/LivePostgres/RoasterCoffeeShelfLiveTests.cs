using CoffeePeek.Shared.Kernel.Options;
using CoffeePeek.Shops.Application.Features.CoffeeCatalog;
using CoffeePeek.Shops.Application.PublicAddresses;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeProductAggregate;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Persistance.CoffeeCatalog;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class RoasterCoffeeShelfLiveTests(ShopsLiveDatabase fixture) : IClassFixture<ShopsLiveDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(12)]
    [InlineData(27)]
    [InlineData(28)]
    public async Task Pages_FilterAvailabilityAndKeepSummaryBeyondEnd(int count)
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        await using var db = fixture.Context(false);
        var roaster = AddRoaster(db);
        for (var i = count - 1; i >= 0; i--) AddProduct(db, roaster, $"Coffee {i:D2}");
        AddProduct(db, roaster, "A draft", status: CoffeePublicationStatus.Draft);
        AddProduct(db, roaster, "A archived", status: CoffeePublicationStatus.Archived);
        AddProduct(db, roaster, "A unavailable", availability: CoffeeAvailability.OutOfStock);
        await db.SaveChangesAsync(Ct);
        var store = Store(db);
        var first = (await store.RoasterShelfAsync(roaster.PublicSlug!, 0, 9, null, Ct))!;
        Assert.Equal(count, first.TotalAvailableCount);
        Assert.Equal(Math.Min(count, 9), first.Items.Length);
        Assert.Equal(Math.Clamp(count - 9, 0, 3), first.PreviewItems.Length);
        Assert.Equal(count > 9, first.HasMore);
        Assert.All(first.Items, b => { Assert.Equal("card", b.Image.Presentation); Assert.Null(b.Image.FallbackUrl); });
        var next = (await store.RoasterShelfAsync(roaster.PublicSlug!, 9, 18, first.ShelfVersion, Ct))!;
        Assert.Equal(first.ShelfVersion, next.ShelfVersion);
        Assert.Equal(Math.Clamp(count - 9, 0, 18), next.Items.Length);
        Assert.Equal(first.PreviewItems.Select(b => b.Id), next.Items.Take(3).Select(b => b.Id));
        Assert.Equal(Enumerable.Range(0, Math.Min(count, 27)).Select(i => $"Coffee {i:D2}"),
            first.Items.Concat(next.Items).Select(b => b.Name));
        var beyond = (await store.RoasterShelfAsync(roaster.PublicSlug!, int.MaxValue, 18, first.ShelfVersion, Ct))!;
        Assert.Empty(beyond.Items); Assert.Empty(beyond.PreviewItems); Assert.False(beyond.HasMore);
        Assert.Equal(count, beyond.TotalAvailableCount);
        Assert.Equal(first.ShelfVersion, beyond.ShelfVersion);
    }

    [Fact]
    public async Task Prices_SelectOneOfferInPreferredCurrencyAndUseLargerWeightForTies()
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        await using var db = fixture.Context(false);
        var roaster = AddRoaster(db);
        var product = AddProduct(db, roaster, "Coffee");
        var source = product.Sources.Single();
        source.AttachVariant(new(source, "byn-cheap", 100, 15, "BYN", CoffeeAvailability.InStock));
        source.AttachVariant(new(source, "byn-cheap-larger", 250, 15, "BYN", CoffeeAvailability.InStock));
        source.AttachVariant(new(source, "rub-cheaper-numerically", 1000, 1, "RUB", CoffeeAvailability.InStock));
        source.AttachVariant(new(source, "byn-unavailable", 2000, 1, "BYN", CoffeeAvailability.OutOfStock));
        await db.SaveChangesAsync(Ct);
        var page = (await Store(db).RoasterShelfAsync(roaster.PublicSlug!, 0, 9, null, Ct))!;
        var bag = Assert.Single(page.Items);
        Assert.Equal(15, bag.MinPrice); Assert.Equal("BYN", bag.Currency); Assert.Equal(250, bag.WeightGrams);
        var rub = Assert.Single((await Store(db, new() { PreferredCurrencies = new() { [roaster.Id] = "RUB" } })
            .RoasterShelfAsync(roaster.PublicSlug!, 0, 9, null, Ct))!.Items);
        Assert.Equal(1, rub.MinPrice); Assert.Equal("RUB", rub.Currency); Assert.Equal(1000, rub.WeightGrams);
        source.Variants.Where(v => v.Currency == "BYN").ToList().ForEach(v => v.MarkAvailability(CoffeeAvailability.OutOfStock));
        await db.SaveChangesAsync(Ct);
        var fallback = Assert.Single((await Store(db).RoasterShelfAsync(roaster.PublicSlug!, 0, 9, page.ShelfVersion, Ct))!.Items);
        Assert.Equal("RUB", fallback.Currency); Assert.Equal(1, fallback.MinPrice);
    }

    [Fact]
    public async Task Version_TracksMembershipAndNamesButNotOfferPriceOrPhotos()
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        await using var db = fixture.Context(false);
        var roaster = AddRoaster(db);
        var product = AddProduct(db, roaster, "Coffee");
        await db.SaveChangesAsync(Ct);
        var store = Store(db);
        var first = (await store.RoasterShelfAsync(roaster.PublicSlug!, 0, 9, null, Ct))!;
        var source = product.Sources.Single();
        source.Variants.Single().UpdateOffer(250, 99, "BYN", CoffeeAvailability.InStock, "online", DateTime.UtcNow, null, null, "{}");
        var photo = new CoffeeProductPhoto("coffees/test.jpg", "https://example.com/photo.jpg", "test.jpg", "image/jpeg", 100, Guid.NewGuid());
        source.AttachPhoto(photo);
        db.Add(photo); // Import explicitly adds new child rows with preallocated IDs too.
        await db.SaveChangesAsync(Ct);
        var refreshed = (await store.RoasterShelfAsync(roaster.PublicSlug!, 0, 9, first.ShelfVersion, Ct))!;
        Assert.Equal(99, refreshed.Items[0].MinPrice);
        Assert.NotNull(refreshed.Items[0].Image.FallbackUrl);
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"CoffeeProducts\" SET \"Name\" = 'Renamed' WHERE \"Id\" = {product.Id}", Ct);
        await Assert.ThrowsAsync<CoffeeShelfChangedException>(() => store.RoasterShelfAsync(roaster.PublicSlug!, 9, 18, first.ShelfVersion, Ct));
        var renamed = (await store.RoasterShelfAsync(roaster.PublicSlug!, 0, 9, null, Ct))!;
        source.Variants.Single().MarkAvailability(CoffeeAvailability.OutOfStock);
        await db.SaveChangesAsync(Ct);
        await Assert.ThrowsAsync<CoffeeShelfChangedException>(() => store.RoasterShelfAsync(roaster.PublicSlug!, 9, 18, renamed.ShelfVersion, Ct));
    }

    [Fact]
    public async Task Parameters_RequireVersionClampLimitAndReturn404ForUnknownRoaster()
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        await using var db = fixture.Context(false);
        var roaster = AddRoaster(db);
        await db.SaveChangesAsync(Ct);
        var store = Store(db);
        await Assert.ThrowsAsync<CoffeeCatalogException>(() => store.RoasterShelfAsync(roaster.PublicSlug!, -1, 18, null, Ct));
        await Assert.ThrowsAsync<CoffeeCatalogException>(() => store.RoasterShelfAsync(roaster.PublicSlug!, 9, 18, null, Ct));
        await Assert.ThrowsAsync<CoffeeCatalogException>(() => store.RoasterShelfAsync(roaster.PublicSlug!, 9, 18, " ", Ct));
        Assert.Equal(1, (await store.RoasterShelfAsync(roaster.PublicSlug!, 0, -5, null, Ct))!.Limit);
        Assert.Equal(36, (await store.RoasterShelfAsync(roaster.PublicSlug!, 0, 100, null, Ct))!.Limit);
        Assert.Null(await store.RoasterShelfAsync("missing-roaster", 0, 18, null, Ct));
    }

    [Fact]
    public async Task Order_IsCaseInsensitiveAndIgnoresMissingPhotosAndDescription()
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        await using var db = fixture.Context(false);
        var roaster = AddRoaster(db);
        var alpha = AddProduct(db, roaster, "alpha");
        AddProduct(db, roaster, "Beta");
        AddProduct(db, roaster, "Арабика");
        AddProduct(db, roaster, "бразилия");
        AddProduct(db, roaster, "Duplicate");
        AddProduct(db, roaster, "Duplicate");
        var withPhoto = AddProduct(db, roaster, "Zulu");
        withPhoto.Sources.Single().AttachPhoto(new("coffees/zulu.jpg", "https://example.com/zulu.jpg", "zulu.jpg", "image/jpeg", 10, Guid.NewGuid()));
        await db.SaveChangesAsync(Ct);
        var store = Store(db);
        var first = (await store.RoasterShelfAsync(roaster.PublicSlug!, 0, 3, null, Ct))!;
        var next = (await store.RoasterShelfAsync(roaster.PublicSlug!, 3, 18, first.ShelfVersion, Ct))!;
        var combined = first.Items.Concat(next.Items).ToArray();
        Assert.Equal(alpha.Id, first.Items[0].Id);
        Assert.Equal(new[] { "alpha", "Beta", "Duplicate", "Duplicate", "Zulu", "Арабика", "бразилия" }, combined.Select(p => p.Name));
        Assert.Equal(7, combined.Select(p => p.Id).Distinct().Count());
        var again = (await store.RoasterShelfAsync(roaster.PublicSlug!, 0, 18, null, Ct))!;
        Assert.Equal(combined.Select(p => p.Id), again.Items.Select(p => p.Id));
    }

    private static Roaster AddRoaster(ShopsDbContext db)
    {
        var roaster = new Roaster("Roast"); roaster.SetPublicSlug($"roast-{roaster.Id:N}");
        db.Roasters.Add(roaster); return roaster;
    }

    private static CoffeeProduct AddProduct(ShopsDbContext db, Roaster roaster, string name,
        CoffeePublicationStatus status = CoffeePublicationStatus.Published,
        CoffeeAvailability availability = CoffeeAvailability.InStock)
    {
        var p = new CoffeeProduct(roaster.Id, new(name, null, "roasted_beans", "whole_beans", "unknown",
            null, null, null, null, null, [], [], [], []));
        p.SetPublicSlug($"coffee-{p.Id:N}"); p.SetStatus(status);
        var source = new CoffeeProductSource(p, "example.com", p.Id.ToString(), "https://example.com/coffee");
        p.AttachSource(source);
        source.AttachVariant(new(source, p.Id.ToString(), 250, 32, "BYN", availability));
        db.CoffeeProducts.Add(p); return p;
    }

    private static CoffeeCatalogStore Store(ShopsDbContext db, RoasterCoffeeShelfOptions? options = null) => new(db,
        Options.Create(new MediaPublicUrlOptions { PublicEndpoint = "https://media.example", ShopBucketName = "shops" }),
        Options.Create(new CoffeeImportOptions()), Mock.Of<IPublicAddressService>(), NullLogger<CoffeeCatalogStore>.Instance,
        Options.Create(options ?? new()));
}
