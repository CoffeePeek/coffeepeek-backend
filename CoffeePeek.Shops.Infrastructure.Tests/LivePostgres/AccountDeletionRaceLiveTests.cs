using CoffeePeek.Contract.Dtos.Discovery;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Discovery;
using CoffeePeek.Shops.Application.Features.Shelf;
using CoffeePeek.Shops.Application.PublicAddresses;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.MenuAggregate;
using CoffeePeek.Shops.Domain.Aggregates.ShelfAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Discovery;
using CoffeePeek.Shops.Persistance.Shelf;
using CoffeePeek.Testing;
using Microsoft.EntityFrameworkCore;
using Moq;
using Wolverine;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

/// <summary>A request accepted before the account was deleted must not leave data behind, whichever side commits first.</summary>
[Trait("Category", LivePostgresServer.Category)]
public sealed class AccountDeletionRaceLiveTests : IClassFixture<ShopsLiveDatabase>
{
    private readonly ShopsLiveDatabase fixture;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public AccountDeletionRaceLiveTests(ShopsLiveDatabase fixture)
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        this.fixture = fixture;
    }

    [Theory]
    [InlineData("favorite")]
    [InlineData("want-to-try")]
    [InlineData("collection")]
    [InlineData("bag")]
    [InlineData("visibility")]
    public async Task WriteThatCommitsDuringCleanup_IsDeleted(string area)
    {
        var owner = Guid.NewGuid();
        var slug = await SeedDrinkAsync();
        await using var writer = fixture.Context(false);
        await using var writing = await writer.Database.BeginTransactionAsync(Ct);
        await WriteAsync(writer, area, owner, slug);

        await using var cleaner = fixture.Context(false);
        await using var cleaning = await cleaner.Database.BeginTransactionAsync(Ct);
        var cleanup = CleanAsync(cleaner, area, owner);
        await WaitUntilBlockedAsync(area, owner);
        await writing.CommitAsync(Ct);
        await cleanup;
        await cleaning.CommitAsync(Ct);

        Assert.Equal(0, await CountAsync(area, owner));
    }

    [Theory]
    [InlineData("favorite")]
    [InlineData("want-to-try")]
    [InlineData("collection")]
    [InlineData("bag")]
    [InlineData("visibility")]
    public async Task WriteThatWaitsForCleanup_IsRejectedAndLeavesNothing(string area)
    {
        var owner = Guid.NewGuid();
        var slug = await SeedDrinkAsync();
        await using var cleaner = fixture.Context(false);
        await using var cleaning = await cleaner.Database.BeginTransactionAsync(Ct);
        await CleanAsync(cleaner, area, owner);

        await using var writer = fixture.Context(false);
        await using var writing = await writer.Database.BeginTransactionAsync(Ct);
        var write = WriteAsync(writer, area, owner, slug);
        await WaitUntilBlockedAsync(area, owner);
        await cleaning.CommitAsync(Ct);

        var rejected = await Assert.ThrowsAsync<ConflictException>(() => write);
        Assert.Equal("ACCOUNT_DELETED", rejected.ErrorCode);
        await writing.RollbackAsync(Ct);
        Assert.Equal(0, await CountAsync(area, owner));
    }

    private async Task WaitUntilBlockedAsync(string area, Guid owner)
    {
        var lockName = area is "bag" or "visibility" ? "shelf:" + owner : "saved-collections:" + owner.ToString("N");
        await using var db = fixture.Context(false);
        var key = await db.Database.SqlQuery<long>($"""SELECT hashtextextended({lockName}, 0) AS "Value" """).SingleAsync(Ct);
        await LivePostgresServer.WaitForAdvisoryWaitersAsync(fixture.ConnectionString, key, 1, Ct);
    }

    private async Task<string> SeedDrinkAsync()
    {
        var slug = "race-" + Guid.NewGuid().ToString("N")[..12];
        await using var db = fixture.Context(false);
        db.CoffeeDrinkDefinitions.Add(CoffeeDrinkDefinition.CreateWithId(Guid.NewGuid(), slug, slug, slug,
            CoffeeDrinkCategory.Espresso, slug, 1));
        await db.SaveChangesAsync(Ct);
        return slug;
    }

    private async Task<string> SeedShopAsync()
    {
        var slug = "race-" + Guid.NewGuid().ToString("N")[..12];
        await using var db = fixture.Context(false);
        var city = new City(slug);
        var shop = ShopsLiveDatabase.NewShop(slug, city.Id);
        shop.SetPublicSlug(slug);
        db.AddRange(city, shop);
        await db.SaveChangesAsync(Ct);
        return slug;
    }

    private async Task WriteAsync(ShopsDbContext db, string area, Guid owner, string slug)
    {
        switch (area)
        {
            case "favorite": await Favorites(db).SetAsync(owner, "drink", slug, true, Ct); break;
            case "want-to-try": await WantToTry(db).SetAsync(owner, await SeedShopAsync(), true, Ct); break;
            case "collection": await Collections(db).CreateAsync(owner, new() { Title = "Late" }, Ct); break;
            case "visibility": await Shelf(db).SetVisibilityAsync(owner, false, Ct); break;
            default:
                var bags = new ShelfBagRepository(db);
                await bags.LockOwnerAsync(owner, Ct);
                var bag = ShelfBag.Create(Guid.NewGuid(), owner,
                    new ShelfBagDetails(null, "Late", null, null, null, null, null), null, DateTime.UtcNow);
                new ShelfLineup(owner, []).AddToFront(bag);
                bags.Add(bag);
                await db.SaveChangesAsync(Ct);
                break;
        }
    }

    private static async Task CleanAsync(ShopsDbContext db, string area, Guid owner)
    {
        switch (area)
        {
            case "favorite": await Favorites(db).DeleteForOwnerAsync(owner, Ct); break;
            case "want-to-try": await WantToTry(db).DeleteForOwnerAsync(owner, Ct); break;
            case "collection": await Collections(db).DeleteForOwnerAsync(owner, Ct); break;
            case "visibility": await Shelf(db).DeleteForOwnerAsync(owner, Ct); break;
            default:
                var bags = new ShelfBagRepository(db);
                await bags.LockForAccountDeletionAsync(owner, Ct);
                foreach (var bag in await bags.GetAllAsync(owner, Ct)) bags.Remove(bag);
                await db.SaveChangesAsync(Ct);
                break;
        }
    }

    private async Task<int> CountAsync(string area, Guid owner)
    {
        await using var db = fixture.Context(false);
        return area switch
        {
            "favorite" => await db.DiscoveryFavorites.CountAsync(f => f.UserId == owner, Ct),
            "want-to-try" => await db.WantToTryShops.CountAsync(w => w.UserId == owner, Ct),
            "collection" => await db.SavedCollections.CountAsync(c => c.OwnerId == owner, Ct),
            "visibility" => await db.ShelfProfilePreferences.CountAsync(p => p.OwnerId == owner, Ct),
            _ => await db.ShelfBags.CountAsync(b => b.UserId == owner, Ct)
        };
    }

    private static DiscoveryFavoritesStore Favorites(ShopsDbContext db) => new(db);
    private static WantToTryStore WantToTry(ShopsDbContext db) => new(db);
    private static SavedCollectionsStore Collections(ShopsDbContext db) =>
        new(db, Mock.Of<ICollectionCoverStore>(), Mock.Of<IMessageBus>());
    private static ShelfProfileStore Shelf(ShopsDbContext db) => new(db, Mock.Of<IShelfCatalogLookup>());
}
