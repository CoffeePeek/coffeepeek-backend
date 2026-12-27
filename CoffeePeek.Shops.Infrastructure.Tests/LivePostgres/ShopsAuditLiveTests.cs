using System.Data.Common;
using CoffeePeek.Contract.Dtos.Discovery;
using CoffeePeek.Contract.Events.Account;
using CoffeePeek.Shops.Application.Features.Discovery;
using CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.DiscoveryAggregate;
using CoffeePeek.Shops.Domain.Aggregates.MenuAggregate;
using CoffeePeek.Shops.Domain.Entities;
using CoffeePeek.Shops.Infrastructure.Consumers;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Discovery;
using CoffeePeek.Shops.Persistance.Queries;
using CoffeePeek.Shops.Persistance.Repositories;
using CoffeePeek.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;
using Wolverine;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class ShopsAuditLiveTests : IClassFixture<ShopsLiveDatabase>
{
    private readonly ShopsLiveDatabase fixture;
    private readonly ReadProbe probe = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ShopsAuditLiveTests(ShopsLiveDatabase fixture)
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        this.fixture = fixture;
    }

    [Fact]
    public async Task VisitedShopsAreReadOnlyForThePageAndOncePerShop()
    {
        var user = Guid.NewGuid();
        await using var db = Probed();
        Guid visited = AddShop(db), elsewhere = AddShop(db), erased = AddShop(db), never = AddShop(db);
        db.CheckIns.AddRange(Enumerable.Range(1, 30).SelectMany(day => new[] { Visit(user, visited, day), Visit(user, elsewhere, day) }));
        var deleted = Visit(user, erased, 1); deleted.Delete();
        db.CheckIns.AddRange(deleted, Visit(Guid.NewGuid(), never, 1));
        await db.SaveChangesAsync(Ct);
        var repository = new QueryCheckInRepository(db);
        probe.Reset();

        Assert.Equal([visited], await repository.GetVisitedShopIdsAsync(user, [visited, erased, never], Ct));
        Assert.Equal(1, probe.Rows);
        Assert.Empty(await repository.GetVisitedShopIdsAsync(user, [], Ct));
        Assert.Equal(1, probe.Commands);
    }

    [Fact]
    public async Task LateRenameEventKeepsTheNewestName()
    {
        var user = Guid.NewGuid();
        var changed = new DateTime(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc);
        await using var db = fixture.Context(false);
        var row = Visit(user, AddShop(db), 1);
        db.CheckIns.Add(row);
        await db.SaveChangesAsync(Ct);

        await Rename("latest", changed);
        var version = await State();
        await Rename("earlier", changed.AddMinutes(-1));
        await Rename("latest", changed);
        Assert.Equal(version, await State());
        Assert.Equal("latest", version.Username);
        await Rename("next", changed.AddMinutes(1));
        Assert.Equal("next", (await State()).Username);

        async Task Rename(string name, DateTime at)
        {
            await using var context = fixture.Context(false);
            await using var tx = await context.Database.BeginTransactionAsync(Ct);
            await new UserNameChangedHandler(context).Handle(new() { UserId = user, NewUserName = name, ChangedAt = at }, Ct);
            await tx.CommitAsync(Ct);
        }
        async Task<(string Username, Guid RowVersion)> State()
        {
            var found = await db.CheckIns.AsNoTracking().SingleAsync(c => c.Id == row.Id, Ct);
            return (found.Username, found.RowVersion);
        }
    }

    [Fact]
    public async Task ShortStreakDoesNotReadALongHistoryAndALongStreakIsCountedWhole()
    {
        Guid brief = Guid.NewGuid(), loyal = Guid.NewGuid(), idle = Guid.NewGuid();
        await using var db = Probed();
        var shop = AddShop(db);
        db.CheckIns.AddRange(Visit(brief, shop, 0), Visit(brief, shop, 1));
        db.CheckIns.AddRange(Enumerable.Range(20, 1000).Select(day => Visit(brief, shop, day)));
        db.CheckIns.AddRange(Enumerable.Range(1, 60).Select(day => Visit(loyal, shop, day)));
        await db.SaveChangesAsync(Ct);
        var reader = new CheckInStreakReader(db, TimeProvider.System);
        probe.Reset();

        Assert.Equal(2, (await reader.ReadAsync(brief, "Europe/Minsk", Ct)).Days);
        Assert.Equal((2, 1), (probe.Rows, probe.Commands));
        var feed = await reader.ReadManyAsync([brief, loyal, idle], TimeZoneInfo.Utc, Ct);
        Assert.Equal((2, 60, 0), (feed[brief].Days, feed[loyal].Days, feed[idle].Days));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(40)]
    public async Task ShareLinkReadsDoNotGrowWithTheSelection(int size)
    {
        var owner = Guid.NewGuid();
        await using var db = Probed();
        var roasters = Enumerable.Range(0, size).Select(_ => NewRoaster()).ToArray();
        db.Roasters.AddRange(roasters);
        db.DiscoveryFavorites.AddRange(roasters.Select(r => new DiscoveryFavorite(owner, "roaster", r.Id)));
        await db.SaveChangesAsync(Ct);
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        probe.Reset();

        var created = await new FavoriteCollectionsStore(db).CreateAsync(owner, new() { Title = "Shared", Items = [.. roasters.Select(Item)] }, Ct);

        Assert.Equal(roasters.Select(r => r.PublicSlug), created.Items.Select(i => i.Address!.Slug));
        Assert.InRange(probe.Commands, 1, 14);
        var repeated = await Assert.ThrowsAsync<DiscoveryException>(() => new FavoriteCollectionsStore(db)
            .CreateAsync(owner, new() { Title = "Twice", Items = [Item(roasters[0]), Item(roasters[0])] }, Ct));
        Assert.Equal("INVALID_COLLECTION", repeated.ErrorCode);
    }

    [Fact]
    public async Task ConcurrentShareLinksRespectTheLimit()
    {
        var owner = Guid.NewGuid();
        var place = NewRoaster();
        await using (var db = fixture.Context(false))
        {
            var favorite = new DiscoveryFavorite(owner, "roaster", place.Id);
            db.AddRange(place, favorite);
            db.FavoriteCollections.AddRange(Enumerable.Range(1, 99).Select(i => new FavoriteCollection(owner, $"Link {i}", [favorite])));
            await db.SaveChangesAsync(Ct);
        }

        var results = await Task.WhenAll(CreateAsync("First"), CreateAsync("Second"));

        Assert.Equal([null, "COLLECTION_LIMIT"], results.Order());
        await using var read = fixture.Context(false);
        Assert.Equal(100, (await new FavoriteCollectionsStore(read).ListAsync(owner, Ct)).Length);
        Assert.Equal(100, await read.FavoriteCollections.CountAsync(c => c.OwnerId == owner && c.RevokedAtUtc == null, Ct));

        async Task<string?> CreateAsync(string title)
        {
            await using var db = fixture.Context(false);
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            try { await new FavoriteCollectionsStore(db).CreateAsync(owner, new() { Title = title, Items = [Item(place)] }, Ct); }
            catch (DiscoveryException error) { return error.ErrorCode; }
            await tx.CommitAsync(Ct);
            return null;
        }
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task DefaultListDoesNotCountTowardTheLimitInAnyOrder(bool defaultFirst, bool adopted)
    {
        var owner = Guid.NewGuid();
        await using var db = fixture.Context(false);
        db.SavedCollections.AddRange(Enumerable.Range(1, 99).Select(i => SavedCollection.CreateList(owner, Guid.NewGuid(), $"List {i}", null, "private")));
        if (adopted) db.SavedCollections.Add(SavedCollection.CreateList(owner, Guid.NewGuid(), "Избранное", null, "private"));
        await db.SaveChangesAsync(Ct);
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var lists = Lists(db);

        if (defaultFirst) await Default();
        if (!adopted) await lists.CreateAsync(owner, new() { Title = "Hundredth" }, Ct);
        var first = await Default();
        Assert.Equal(first, await Default());
        if (adopted) await lists.CreateAsync(owner, new() { Title = "Hundredth" }, Ct);
        var refused = await Assert.ThrowsAsync<DiscoveryException>(() => lists.CreateAsync(owner, new() { Title = "One more" }, Ct));

        Assert.Equal("COLLECTION_LIMIT", refused.ErrorCode);
        Assert.Equal(101, await db.SavedCollections.CountAsync(c => c.OwnerId == owner, Ct));

        async Task<Guid> Default() => (await lists.CreateAsync(owner, new() { Title = "Избранное", IsDefault = true }, Ct)).Id;
    }

    [Fact]
    public async Task HiddenShopAndDrinkCanBeUnmarkedButNotMarked()
    {
        var owner = Guid.NewGuid();
        var suffix = Guid.NewGuid().ToString("N")[..12];
        // With public addresses on, as in production.
        await using var db = fixture.Context();
        var city = new City("Hidden city " + suffix);
        var shop = ShopsLiveDatabase.NewShop("Hidden shop", city.Id);
        shop.SetPublicSlug("hidden-" + suffix);
        shop.SetLocation(city.Id, "Street", 53.9m, 27.56m);
        var drink = CoffeeDrinkDefinition.CreateWithId(Guid.NewGuid(), "drink-" + suffix, "Напиток", "Drink", CoffeeDrinkCategory.Espresso, "", 1);
        db.AddRange(city, shop, drink);
        await db.SaveChangesAsync(Ct);
        var favorites = new DiscoveryFavoritesStore(db);
        await Mark(true);
        await Show(false);

        Assert.Equal(404, (await Assert.ThrowsAsync<DiscoveryException>(() => favorites.SetAsync(Guid.NewGuid(), "coffee_shop", shop.PublicSlug!, true, Ct))).StatusCode);
        Assert.Equal(404, (await Assert.ThrowsAsync<DiscoveryException>(() => favorites.SetAsync(Guid.NewGuid(), "drink", drink.Slug, true, Ct))).StatusCode);
        await Mark(false);
        await Mark(false);
        await Show(true);

        Assert.Empty(await favorites.ListAsync(owner, Ct));
        Assert.False(await db.Set<SavedCollectionItem>().AnyAsync(i => i.EntityId == shop.Id, Ct));

        async Task Mark(bool favorite)
        {
            await favorites.SetAsync(owner, "coffee_shop", shop.PublicSlug!, favorite, Ct);
            await favorites.SetAsync(owner, "drink", drink.Slug, favorite, Ct);
        }
        async Task Show(bool visible)
        {
            await db.Shops.Where(s => s.Id == shop.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsHidden, !visible), Ct);
            await db.CoffeeDrinkDefinitions.Where(d => d.Id == drink.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, visible), Ct);
        }
    }

    [Fact]
    public async Task HiddenShopCanLeaveAListButNotJoinOne()
    {
        var owner = Guid.NewGuid();
        var suffix = Guid.NewGuid().ToString("N")[..12];
        await using var db = fixture.Context();
        var city = new City("Listed city " + suffix);
        var shop = ShopsLiveDatabase.NewShop("Listed shop", city.Id);
        shop.SetPublicSlug("listed-" + suffix);
        shop.SetLocation(city.Id, "Street", 53.9m, 27.56m);
        db.AddRange(city, shop);
        await db.SaveChangesAsync(Ct);
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var lists = Lists(db);
        var list = await lists.CreateAsync(owner, new() { Title = "Mine", Items = [new() { Kind = "coffee_shop", Slug = shop.PublicSlug! }] }, Ct);
        await db.Shops.Where(s => s.Id == shop.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsHidden, true), Ct);

        var removed = await lists.SetMembershipAsync(owner, "coffee_shop", shop.PublicSlug!, [], Ct);
        Assert.False(removed.IsFavorite);
        Assert.Empty((await lists.GetAsync(owner, list.Id, Ct))!.Items);
        var refused = await Assert.ThrowsAsync<DiscoveryException>(() => lists.SetMembershipAsync(owner, "coffee_shop", shop.PublicSlug!, [list.Id], Ct));
        Assert.Equal("COLLECTION_CHANGED", refused.ErrorCode);
    }

    private static Guid AddShop(ShopsDbContext db)
    {
        var city = new City("Visited city " + Guid.NewGuid().ToString("N"));
        var shop = ShopsLiveDatabase.NewShop("Visited shop", city.Id);
        db.AddRange(city, shop);
        return shop.Id;
    }

    private static CheckIn Visit(Guid user, Guid shop, int daysAgo)
    {
        var row = CheckIn.CreateUnified(user, shop, "author", "visit", Rating.Create(4, 4, 4), DateTime.UtcNow.AddDays(-daysAgo - 1));
        row.CreatedAtUtc = DateTime.UtcNow.AddDays(-daysAgo);
        return row;
    }

    private static Roaster NewRoaster()
    {
        var roaster = new Roaster("Audit roaster");
        roaster.SetPublicSlug("audit-" + Guid.NewGuid().ToString("N")[..16]);
        return roaster;
    }

    private static FavoriteCollectionSelection Item(Roaster roaster) => new() { Kind = "roaster", Slug = roaster.PublicSlug! };
    private static SavedCollectionsStore Lists(ShopsDbContext db) => new(db, Mock.Of<ICollectionCoverStore>(), Mock.Of<IMessageBus>());
    private ShopsDbContext Probed() => new(new DbContextOptionsBuilder<ShopsDbContext>().UseNpgsql(fixture.ConnectionString).AddInterceptors(probe).Options);

    private sealed class ReadProbe : DbCommandInterceptor
    {
        public int Rows { get; private set; }
        public int Commands { get; private set; }
        public void Reset() => (Rows, Commands) = (0, 0);

        public override InterceptionResult DataReaderDisposing(DbCommand command, DataReaderDisposingEventData eventData, InterceptionResult result)
        {
            // The count includes the last, empty read.
            Rows += eventData.ReadCount - 1;
            Commands++;
            return result;
        }
    }
}
