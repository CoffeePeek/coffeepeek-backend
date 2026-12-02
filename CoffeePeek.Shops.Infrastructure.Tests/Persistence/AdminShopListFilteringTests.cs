using CoffeePeek.Shops.Domain.Aggregates.BrewMethods;
using CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.DiscoveryAggregate;
using CoffeePeek.Shops.Domain.Aggregates.ShopTagAggregate;
using CoffeePeek.Shops.Domain.Entities;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Repositories;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Infrastructure.Tests.Persistence;

public sealed class AdminShopListFilteringTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static ShopsDbContext Database() => new(new DbContextOptionsBuilder<ShopsDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static CoffeeShop Shop(ShopsDbContext db, string name, Guid? city = null, int ageDays = 1,
        PriceRange price = PriceRange.Moderate)
    {
        var shop = new CoffeeShop(null, name, null, price, Guid.NewGuid()) { CreatedAtUtc = DateTime.UtcNow.AddDays(-ageDays) };
        shop.SetLocation(city ?? Guid.NewGuid(), name + " address", 53.9m, 27.56m);
        shop.SetContact(null, null, null, null);
        db.Shops.Add(shop);
        return shop;
    }

    [Theory]
    [InlineData("name")]
    [InlineData("coffeeFocus")]
    [InlineData("dataCompletenessScore")]
    [InlineData("status")]
    [InlineData("createdAtUtc")]
    public async Task SortingOrdersTheWholeResultBeforePaging_WithStableTies(string sortBy)
    {
        await using var db = Database();
        var seed = Enumerable.Range(0, 27).Select(i =>
        {
            var shop = Shop(db, $"Cafe {26 - i:D2}", ageDays: i + 1);
            shop.SetCoffeeFocus((CoffeeFocusType)(1 + i % 3));
            shop.SetStatus((CoffeeShopStatus)(i % 3));
            db.Entry(shop).Property(s => s.DataCompletenessScore).CurrentValue = (short)(i % 5 * 20);
            return shop;
        }).ToArray();
        await db.SaveChangesAsync(Ct);
        Func<CoffeeShop, object?> value = sortBy switch
        {
            "name" => s => s.Name.ToLowerInvariant(),
            "coffeeFocus" => s => s.Type,
            "dataCompletenessScore" => s => s.DataCompletenessScore,
            "status" => s => s.Status,
            _ => s => s.CreatedAtUtc
        };
        var repo = new AdminCoffeeShopQueryRepository(db);
        foreach (var direction in new[] { "asc", "desc" })
        {
            var expected = (direction == "asc" ? seed.OrderBy(value) : seed.OrderByDescending(value)).ThenBy(s => s.Id).Select(s => s.Id);
            var actual = new List<Guid>();
            for (var page = 1; page <= 4; page++)
            {
                var (items, count) = await repo.GetPagedAsync(page, 7, null, null, Ct, options: new() { SortBy = sortBy, SortDirection = direction });
                Assert.Equal(27, count);
                actual.AddRange(items.Select(s => s.Id));
            }
            Assert.Equal(expected, actual);
            Assert.Equal(27, actual.Distinct().Count());
        }
    }

    [Fact]
    public async Task CombinedCatalogAndOperationalFilters_CountOnlyMatchesBeforePaging()
    {
        await using var db = Database();
        var city = Guid.NewGuid();
        var selected = Shop(db, "Кофеёк", city, price: PriceRange.Cheap);
        selected.SetNew(true);
        selected.SetCoffeeFocus(CoffeeFocusType.Specialty);
        selected.SetHidden(true);
        selected.MarkImportedFromFile(DateTime.UtcNow);
        selected.AddPhotos([new ShopPhoto("photo.jpg", "image/jpeg", "shops/selected/photo", 1, Guid.NewGuid())]);
        db.Entry(selected).Property(s => s.DataCompletenessScore).CurrentValue = 70;
        var category = new EquipmentCategory();
        db.Entry(category).Property(x => x.Name).CurrentValue = "Espresso";
        var equipment = new Equipment("Brand", "Machine", category);
        var bean = new CoffeeBean("Bean"); var roaster = new Roaster("Roaster");
        var method = new BrewMethod("V60", BrewMethodCategory.Gravity);
        selected.AddEquipment(equipment); selected.SetBeans([bean]); selected.SetRoasters([roaster]); selected.SetBrewMethods([method]);
        var tag = ShopTag.Create("wifi", "Wi-Fi"); db.ShopTags.Add(tag); selected.SetTags([tag.Id], null);
        Shop(db, "Other city", Guid.NewGuid(), price: PriceRange.Cheap);
        Shop(db, "Same city wrong fields", city, ageDays: 60);
        await db.SaveChangesAsync(Ct);

        var filters = new AdminCoffeeShopListOptions
        {
            CityId = city, Type = CoffeeFocusType.Specialty, PriceRange = PriceRange.Cheap,
            EquipmentIds = [equipment.Id], BeanIds = [bean.Id], RoasterIds = [roaster.Id], BrewMethodIds = [method.Id], TagIds = [tag.Id],
            IsNew = true, HasPhotos = true, IsHidden = true, MinCompleteness = 60
        };
        var repo = new AdminCoffeeShopQueryRepository(db);
        var (items, count) = await repo.GetPagedAsync(1, 1, " КОФЕЕК ", CoffeeShopStatus.Active, Ct, true, filters);
        Assert.Equal(1, count);
        Assert.Equal(selected.Id, Assert.Single(items).Id);
        var (nextPage, sameCount) = await repo.GetPagedAsync(2, 1, "кофеек", null, Ct, true, filters);
        Assert.Empty(nextPage); Assert.Equal(1, sameCount);
        Assert.Equal(3, (await repo.GetPagedAsync(1, 10, null, null, Ct)).TotalCount); // Hidden shops remain manageable.
        Assert.Empty((await repo.GetPagedAsync(1, 10, null, null, Ct, options: filters with { IsHidden = false })).Items);
    }

    [Fact]
    public async Task PersonalFiltersUseOnlyTheAuthenticatedViewer_AndExcludeDeletedVisits()
    {
        await using var db = Database();
        var viewer = Guid.NewGuid(); var other = Guid.NewGuid();
        var mine = Shop(db, "Mine"); var theirs = Shop(db, "Theirs"); var deleted = Shop(db, "Deleted visit");
        db.DiscoveryFavorites.Add(new(viewer, "coffee_shop", mine.Id));
        db.DiscoveryFavorites.Add(new(other, "coffee_shop", theirs.Id));
        db.CheckIns.Add(CheckIn.CreateUnified(viewer, mine.Id, "viewer", "visit", null, DateTime.UtcNow.AddHours(-2)));
        db.CheckIns.Add(CheckIn.CreateUnified(other, theirs.Id, "other", "visit", null, DateTime.UtcNow.AddHours(-2)));
        var removed = CheckIn.CreateUnified(viewer, deleted.Id, "viewer", "visit", null, DateTime.UtcNow.AddHours(-2));
        db.CheckIns.Add(removed); db.Entry(removed).Property(c => c.DeletedAtUtc).CurrentValue = DateTime.UtcNow;
        await db.SaveChangesAsync(Ct);
        var repo = new AdminCoffeeShopQueryRepository(db);
        foreach (var filters in new[] {
            new AdminCoffeeShopListOptions { ViewerUserId = viewer, FavoritesOnly = true },
            new AdminCoffeeShopListOptions { ViewerUserId = viewer, VisitedOnly = true } })
        {
            var (items, count) = await repo.GetPagedAsync(1, 20, null, null, Ct, options: filters);
            Assert.Equal(1, count); Assert.Equal(mine.Id, Assert.Single(items).Id);
            Assert.Empty((await repo.GetPagedAsync(1, 20, null, null, Ct, options: filters with { ViewerUserId = Guid.NewGuid() })).Items);
        }
    }

    [Fact]
    public async Task NewFilterUsesTheModeratedFlagInsteadOfCreationAge_BeforePagingAndCounting()
    {
        await using var db = Database();
        var city = Guid.NewGuid();
        var oldMarked = Shop(db, "A old marked", city, ageDays: 180); oldMarked.SetNew(true);
        var freshUnmarked = Shop(db, "B fresh unmarked", city);
        var oldUnmarked = Shop(db, "C old unmarked", city, ageDays: 180);
        Shop(db, "D other city marked", ageDays: 180).SetNew(true);
        await db.SaveChangesAsync(Ct);
        var repo = new AdminCoffeeShopQueryRepository(db);
        var filters = new AdminCoffeeShopListOptions { CityId = city, IsNew = true, SortBy = "name", SortDirection = "asc" };
        var (marked, total) = await repo.GetPagedAsync(1, 1, null, null, Ct, options: filters);
        Assert.Equal(1, total); Assert.Equal(oldMarked.Id, Assert.Single(marked).Id);
        Assert.Empty((await repo.GetPagedAsync(2, 1, null, null, Ct, options: filters)).Items);
        var firstUnmarked = await repo.GetPagedAsync(1, 1, null, null, Ct, options: filters with { IsNew = false });
        var secondUnmarked = await repo.GetPagedAsync(2, 1, null, null, Ct, options: filters with { IsNew = false });
        Assert.Equal(2, firstUnmarked.TotalCount); Assert.Equal(2, secondUnmarked.TotalCount);
        Assert.Equal(freshUnmarked.Id, Assert.Single(firstUnmarked.Items).Id);
        Assert.Equal(oldUnmarked.Id, Assert.Single(secondUnmarked.Items).Id);
    }

    [Fact]
    public async Task FavoritesIncludeOwnedPrivateAndPublicCollections_WithoutRevokedForeignOrOtherKinds()
    {
        await using var db = Database();
        var viewer = Guid.NewGuid(); var other = Guid.NewGuid();
        var direct = Shop(db, "A direct"); var minePrivate = Shop(db, "B private"); var minePublic = Shop(db, "C public");
        var revoked = Shop(db, "D revoked"); var foreignPrivate = Shop(db, "E foreign private");
        var foreignPublic = Shop(db, "F foreign public"); var notAShopItem = Shop(db, "G roaster item");
        db.DiscoveryFavorites.Add(new(viewer, "coffee_shop", direct.Id));
        db.SavedCollections.Add(SavedCollection.CreateList(viewer, Guid.NewGuid(), "Mine private", null, "private",
            favorites: [new(viewer, "coffee_shop", minePrivate.Id), new(viewer, "coffee_shop", direct.Id)]));
        db.SavedCollections.Add(SavedCollection.CreateList(viewer, Guid.NewGuid(), "Mine public", null, "public",
            favorites: [new(viewer, "coffee_shop", minePublic.Id), new(viewer, "coffee_shop", direct.Id)]));
        var revokedCollection = SavedCollection.CreateList(viewer, Guid.NewGuid(), "Revoked", null, "private",
            favorites: [new(viewer, "coffee_shop", revoked.Id)]);
        revokedCollection.Revoke(); db.SavedCollections.Add(revokedCollection);
        db.SavedCollections.Add(SavedCollection.CreateList(other, Guid.NewGuid(), "Other private", null, "private",
            favorites: [new(other, "coffee_shop", foreignPrivate.Id)]));
        db.SavedCollections.Add(SavedCollection.CreateList(other, Guid.NewGuid(), "Other public", null, "public",
            favorites: [new(other, "coffee_shop", foreignPublic.Id)]));
        db.SavedCollections.Add(SavedCollection.CreateList(viewer, Guid.NewGuid(), "Other kind", null, "private",
            favorites: [new(viewer, "roaster", notAShopItem.Id)]));
        await db.SaveChangesAsync(Ct);
        var repo = new AdminCoffeeShopQueryRepository(db);
        var filters = new AdminCoffeeShopListOptions { ViewerUserId = viewer, FavoritesOnly = true, SortBy = "name", SortDirection = "asc" };
        var ids = new List<Guid>();
        for (var page = 1; page <= 4; page++)
        {
            var result = await repo.GetPagedAsync(page, 1, null, null, Ct, options: filters);
            Assert.Equal(3, result.TotalCount); ids.AddRange(result.Items.Select(s => s.Id));
        }
        Assert.Equal(new[] { direct.Id, minePrivate.Id, minePublic.Id }, ids);
        Assert.Empty((await repo.GetPagedAsync(1, 10, null, null, Ct,
            options: filters with { ViewerUserId = Guid.NewGuid() })).Items);
    }

    [Fact]
    public async Task RatingFilteringAndSortingUseLatestApprovedScorePerAuthorBeforePaging()
    {
        await using var db = Database();
        var low = Shop(db, "Latest lower score"); var high = Shop(db, "Highest", ageDays: 50); var unrated = Shop(db, "Unrated");
        var visitor = Guid.NewGuid();
        Rate(db, low, visitor, 5, 5); Rate(db, low, visitor, 2, 1); Rate(db, low, Guid.NewGuid(), 4, 1);
        Rate(db, high, Guid.NewGuid(), 5, 1);
        await db.SaveChangesAsync(Ct);
        var repo = new AdminCoffeeShopQueryRepository(db);
        var (first, total) = await repo.GetPagedAsync(1, 1, null, null, Ct, options: new() { SortBy = "rating", SortDirection = "desc" });
        Assert.Equal(3, total); Assert.Equal(high.Id, Assert.Single(first).Id);
        var (filtered, count) = await repo.GetPagedAsync(1, 10, null, null, Ct, options: new() { MinRating = 4 });
        Assert.Equal(1, count); Assert.Equal(high.Id, Assert.Single(filtered).Id);
        Assert.Equal(unrated.Id, Assert.Single((await repo.GetPagedAsync(3, 1, null, null, Ct,
            options: new() { SortBy = "rating", SortDirection = "desc" })).Items).Id);
    }

    [Fact]
    public async Task DistanceSortKeepsMissingCoordinatesLastInEitherDirection_AndRadiusChangesTotal()
    {
        await using var db = Database();
        var near = Shop(db, "Near"); near.SetLocation(Guid.NewGuid(), "near", 0.001m, 0m);
        var far = Shop(db, "Far"); far.SetLocation(Guid.NewGuid(), "far", 0.1m, 0m);
        var unknown = Shop(db, "Unknown"); unknown.SetDraftLocation(Guid.NewGuid(), "unknown");
        await db.SaveChangesAsync(Ct);
        var repo = new AdminCoffeeShopQueryRepository(db);
        var filters = new AdminCoffeeShopListOptions { Latitude = 0, Longitude = 0, SortBy = "distance", SortDirection = "asc" };
        foreach (var direction in new[] { "asc", "desc" })
        {
            var ids = new List<Guid>();
            for (var page = 1; page <= 3; page++)
                ids.Add(Assert.Single((await repo.GetPagedAsync(page, 1, null, null, Ct, options: filters with { SortDirection = direction })).Items).Id);
            Assert.Equal(direction == "asc" ? new[] { near.Id, far.Id, unknown.Id } : new[] { far.Id, near.Id, unknown.Id }, ids);
        }
        var (items, count) = await repo.GetPagedAsync(1, 10, null, null, Ct, options: filters with { RadiusKm = .5m });
        Assert.Equal(1, count); Assert.Equal(near.Id, Assert.Single(items).Id);
    }

    [Fact]
    public async Task OpenNowUsesSchedulesAndBusinessStatus_WithoutTreatingUnknownHoursAsClosed()
    {
        await using var db = Database();
        var open = Shop(db, "Open"); var closed = Shop(db, "Closed"); var unknown = Shop(db, "Unknown");
        var allWeek = Enum.GetValues<DayOfWeek>().Select(day => ShopSchedule.Create(day, false,
            [ShopScheduleInterval.Create(TimeSpan.Zero, TimeSpan.FromDays(1))])).ToList();
        open.AddSchedule(allWeek); closed.SetStatus(CoffeeShopStatus.TemporarilyClosed);
        await db.SaveChangesAsync(Ct);
        var repo = new AdminCoffeeShopQueryRepository(db);
        Assert.Equal(open.Id, Assert.Single((await repo.GetPagedAsync(1, 10, null, null, Ct, options: new() { IsOpen = true })).Items).Id);
        Assert.Equal(closed.Id, Assert.Single((await repo.GetPagedAsync(1, 10, null, null, Ct, options: new() { IsOpen = false })).Items).Id);
    }

    private static void Rate(ShopsDbContext db, CoffeeShop shop, Guid user, int score, int daysAgo)
    {
        var time = DateTime.UtcNow.AddDays(-daysAgo);
        var row = CheckIn.CreateUnified(user, shop.Id, "author", "visit", Rating.Create(score, score, score), time, CheckInVisibility.Public);
        row.CreatedAtUtc = time;
        row.ApplyModerationDecision(1, Guid.NewGuid(), 1, CheckInModerationState.Approved, null, time);
        db.CheckIns.Add(row);
    }
}
