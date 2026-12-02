using CoffeePeek.Shops.Domain.Aggregates.BrewMethods;
using CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.DiscoveryAggregate;
using CoffeePeek.Shops.Domain.Aggregates.ShopTagAggregate;
using CoffeePeek.Shops.Domain.Entities;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Repositories;
using CoffeePeek.Testing;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class AdminShopListLiveTests : IClassFixture<ShopsLiveDatabase>
{
    private readonly ShopsLiveDatabase fixture;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public AdminShopListLiveTests(ShopsLiveDatabase fixture)
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        this.fixture = fixture;
    }

    [Fact]
    public async Task GlobalSortsAndCombinedFilters_ExecuteAgainstPostgresBeforePagination()
    {
        await using var db = fixture.Context(false);
        var prefix = "admin-list-" + Guid.NewGuid().ToString("N")[..10];
        var city = new City(prefix); db.Cities.Add(city);
        var viewer = Guid.NewGuid();
        var selected = AddShop(db, city, prefix + " Alpha", 60);
        selected.SetCoffeeFocus(CoffeeFocusType.Specialty); selected.SetPriceRange(PriceRange.Cheap);
        selected.SetLocation(city.Id, "Selected street", 53.901m, 27.56m);
        selected.MarkImportedFromFile(DateTime.UtcNow);
        selected.AddPhotos([new ShopPhoto("photo.jpg", "image/jpeg", prefix + "/photo", 1, viewer)]);
        selected.AddSchedule(Enum.GetValues<DayOfWeek>().Select(day => ShopSchedule.Create(day, false,
            [ShopScheduleInterval.Create(TimeSpan.Zero, TimeSpan.FromDays(1))])).ToList());
        var category = new EquipmentCategory(); db.Entry(category).Property(c => c.Name).CurrentValue = prefix;
        var equipment = new Equipment(prefix, "model", category);
        var bean = new CoffeeBean(prefix); var roaster = new Roaster(prefix);
        var brew = new BrewMethod(prefix, BrewMethodCategory.Gravity);
        selected.AddEquipment(equipment); selected.SetBeans([bean]); selected.SetRoasters([roaster]); selected.SetBrewMethods([brew]);
        var tag = ShopTag.Create(prefix, prefix); db.ShopTags.Add(tag); selected.SetTags([tag.Id], viewer);
        var newest = AddShop(db, city, prefix + " Bravo", 1);
        newest.SetLocation(city.Id, "Far street", 54.9m, 27.56m);
        var unknown = AddShop(db, city, prefix + " Charlie", 2);
        unknown.SetDraftLocation(city.Id, "No coordinates");
        db.DiscoveryFavorites.Add(new(viewer, "coffee_shop", selected.Id));
        Rate(db, selected, viewer, 5);
        Rate(db, newest, Guid.NewGuid(), 2);
        await db.SaveChangesAsync(Ct);
        // The live context stamps newly added entities; establish historical fixture dates afterwards.
        selected.CreatedAtUtc = DateTime.UtcNow.AddDays(-60);
        newest.CreatedAtUtc = DateTime.UtcNow.AddDays(-1);
        unknown.CreatedAtUtc = DateTime.UtcNow.AddDays(-2);
        await db.SaveChangesAsync(Ct);

        var repo = new AdminCoffeeShopQueryRepository(db);
        var baseFilters = new AdminCoffeeShopListOptions { CityId = city.Id, SortBy = "name", SortDirection = "asc" };
        var firstByName = await repo.GetPagedAsync(1, 1, prefix, null, Ct, options: baseFilters);
        Assert.Equal(3, firstByName.TotalCount); Assert.Equal(selected.Id, Assert.Single(firstByName.Items).Id);
        var secondByName = await repo.GetPagedAsync(2, 1, prefix, null, Ct, options: baseFilters);
        Assert.Equal(newest.Id, Assert.Single(secondByName.Items).Id);
        var firstByRating = await repo.GetPagedAsync(1, 1, prefix, null, Ct,
            options: baseFilters with { SortBy = "rating", SortDirection = "desc" });
        Assert.Equal(selected.Id, Assert.Single(firstByRating.Items).Id);
        var firstByCompleteness = await repo.GetPagedAsync(1, 1, prefix, null, Ct,
            options: baseFilters with { SortBy = "dataCompletenessScore", SortDirection = "desc" });
        Assert.Equal(selected.Id, Assert.Single(firstByCompleteness.Items).Id);

        var origin = baseFilters with { Latitude = 53.9m, Longitude = 27.56m, SortBy = "distance" };
        foreach (var direction in new[] { "asc", "desc" })
        {
            var first = await repo.GetPagedAsync(1, 1, prefix, null, Ct, options: origin with { SortDirection = direction });
            Assert.Equal(direction == "asc" ? selected.Id : newest.Id, Assert.Single(first.Items).Id);
            var last = await repo.GetPagedAsync(3, 1, prefix, null, Ct, options: origin with { SortDirection = direction });
            Assert.Equal(unknown.Id, Assert.Single(last.Items).Id);
        }
        var rich = origin with {
            Type = CoffeeFocusType.Specialty, PriceRange = PriceRange.Cheap,
            EquipmentIds = [equipment.Id], BeanIds = [bean.Id], RoasterIds = [roaster.Id], BrewMethodIds = [brew.Id], TagIds = [tag.Id],
            IsOpen = true, IsNew = false, HasPhotos = true, IsHidden = false, MinCompleteness = 15, MinRating = 4,
            FavoritesOnly = true, VisitedOnly = true, ViewerUserId = viewer, RadiusKm = 3
        };
        foreach (var (name, filters) in new (string, AdminCoffeeShopListOptions)[] {
            ("type", baseFilters with { Type = rich.Type }), ("price", baseFilters with { PriceRange = rich.PriceRange }),
            ("equipment", baseFilters with { EquipmentIds = rich.EquipmentIds }), ("beans", baseFilters with { BeanIds = rich.BeanIds }),
            ("roasters", baseFilters with { RoasterIds = rich.RoasterIds }), ("brewing", baseFilters with { BrewMethodIds = rich.BrewMethodIds }),
            ("tags", baseFilters with { TagIds = rich.TagIds }), ("open", baseFilters with { IsOpen = true }),
            ("new", baseFilters with { IsNew = false }), ("photos", baseFilters with { HasPhotos = true }),
            ("completeness", baseFilters with { MinCompleteness = 15 }), ("rating", baseFilters with { MinRating = 4 }),
            ("favorites", baseFilters with { FavoritesOnly = true, ViewerUserId = viewer }),
            ("visited", baseFilters with { VisitedOnly = true, ViewerUserId = viewer }),
            ("radius", origin with { RadiusKm = 3 }) })
        {
            var individual = await repo.GetPagedAsync(1, 100, prefix, null, Ct, options: filters);
            Assert.True(individual.Items.Any(s => s.Id == selected.Id), name);
        }
        var match = await repo.GetPagedAsync(1, 1, prefix, CoffeeShopStatus.Active, Ct, true, rich);
        Assert.Equal(1, match.TotalCount); Assert.Equal(selected.Id, Assert.Single(match.Items).Id);
        var emptyPage = await repo.GetPagedAsync(2, 1, prefix, CoffeeShopStatus.Active, Ct, true, rich);
        Assert.Equal(1, emptyPage.TotalCount); Assert.Empty(emptyPage.Items);
    }

    [Fact]
    public async Task ManualNewFlagsAndCollectionFavorites_CombineBeforePagingInPostgres()
    {
        await using var db = fixture.Context(false);
        var prefix = "admin-library-" + Guid.NewGuid().ToString("N")[..10];
        var city = new City(prefix); db.Cities.Add(city);
        var viewer = Guid.NewGuid(); var other = Guid.NewGuid();
        var directOldMarked = AddShop(db, city, prefix + " A direct", 180); directOldMarked.SetNew(true);
        var privateFreshUnmarked = AddShop(db, city, prefix + " B private", 1);
        var publicOldMarked = AddShop(db, city, prefix + " C public", 180); publicOldMarked.SetNew(true);
        var revoked = AddShop(db, city, prefix + " D revoked", 1);
        var foreign = AddShop(db, city, prefix + " E foreign", 1);
        var otherKind = AddShop(db, city, prefix + " F roaster", 1);
        db.DiscoveryFavorites.Add(new(viewer, "coffee_shop", directOldMarked.Id));
        db.SavedCollections.Add(SavedCollection.CreateList(viewer, Guid.NewGuid(), prefix + " private", null, "private",
            favorites: [new(viewer, "coffee_shop", privateFreshUnmarked.Id), new(viewer, "coffee_shop", directOldMarked.Id)]));
        db.SavedCollections.Add(SavedCollection.CreateList(viewer, Guid.NewGuid(), prefix + " public", null, "public",
            favorites: [new(viewer, "coffee_shop", publicOldMarked.Id)]));
        var revokedCollection = SavedCollection.CreateList(viewer, Guid.NewGuid(), prefix + " revoked", null, "private",
            favorites: [new(viewer, "coffee_shop", revoked.Id)]);
        revokedCollection.Revoke(); db.SavedCollections.Add(revokedCollection);
        db.SavedCollections.Add(SavedCollection.CreateList(other, Guid.NewGuid(), prefix + " foreign", null, "public",
            favorites: [new(other, "coffee_shop", foreign.Id)]));
        db.SavedCollections.Add(SavedCollection.CreateList(viewer, Guid.NewGuid(), prefix + " wrong kind", null, "private",
            favorites: [new(viewer, "roaster", otherKind.Id)]));
        await db.SaveChangesAsync(Ct);
        // Creation dates deliberately contradict the moderation-controlled labels.
        directOldMarked.CreatedAtUtc = DateTime.UtcNow.AddDays(-180);
        publicOldMarked.CreatedAtUtc = DateTime.UtcNow.AddDays(-180);
        await db.SaveChangesAsync(Ct);

        var repo = new AdminCoffeeShopQueryRepository(db);
        var filters = new AdminCoffeeShopListOptions { CityId = city.Id, ViewerUserId = viewer,
            FavoritesOnly = true, SortBy = "name", SortDirection = "asc" };
        var expected = new[] { directOldMarked.Id, privateFreshUnmarked.Id, publicOldMarked.Id };
        for (var page = 1; page <= 4; page++)
        {
            var result = await repo.GetPagedAsync(page, 1, prefix, null, Ct, options: filters);
            Assert.Equal(3, result.TotalCount);
            Assert.Equal(expected.Skip(page - 1).Take(1), result.Items.Select(s => s.Id));
        }
        var marked = await repo.GetPagedAsync(1, 10, prefix, null, Ct, options: filters with { IsNew = true });
        Assert.Equal(2, marked.TotalCount);
        Assert.Equal(new[] { directOldMarked.Id, publicOldMarked.Id }, marked.Items.Select(s => s.Id));
        var unmarked = await repo.GetPagedAsync(1, 10, prefix, null, Ct, options: filters with { IsNew = false });
        Assert.Equal(1, unmarked.TotalCount); Assert.Equal(privateFreshUnmarked.Id, Assert.Single(unmarked.Items).Id);
        var foreignViewer = await repo.GetPagedAsync(1, 10, prefix, null, Ct,
            options: filters with { ViewerUserId = Guid.NewGuid() });
        Assert.Equal(0, foreignViewer.TotalCount); Assert.Empty(foreignViewer.Items);
    }

    private static CoffeeShop AddShop(ShopsDbContext db, City city, string name, int daysAgo)
    {
        var shop = new CoffeeShop(null, name, null, PriceRange.Moderate, Guid.NewGuid()) { CreatedAtUtc = DateTime.UtcNow.AddDays(-daysAgo) };
        shop.SetLocation(city.Id, name + " street", 53.9m, 27.56m);
        shop.SetContact(null, null, null, null);
        db.Shops.Add(shop);
        return shop;
    }

    private static void Rate(ShopsDbContext db, CoffeeShop shop, Guid user, int score)
    {
        var time = DateTime.UtcNow.AddHours(-2);
        var checkIn = CheckIn.CreateUnified(user, shop.Id, "author", "visit", Rating.Create(score, score, score), time, CheckInVisibility.Public);
        checkIn.ApplyModerationDecision(1, Guid.NewGuid(), 1, CheckInModerationState.Approved, null, time);
        db.CheckIns.Add(checkIn);
    }
}
