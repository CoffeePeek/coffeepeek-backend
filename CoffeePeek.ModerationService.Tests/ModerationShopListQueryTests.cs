using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.Moderation.Application.Mapper;
using CoffeePeek.Moderation.Domain.Aggregates;
using CoffeePeek.Moderation.Domain.Aggregates.Enums;
using CoffeePeek.Moderation.Domain.Common.Enums;
using CoffeePeek.Shared.Kernel.Options;
using CoffeeShop.Moderation.Persistence.Configuration;
using CoffeeShop.Moderation.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.ModerationService.Tests;

public sealed class ModerationShopListQueryTests
{
    [Theory]
    [InlineData("address")]
    [InlineData("description")]
    public async Task NullableTextOrdering_IsGlobalAndKeepsMissingValuesLast(string field)
    {
        await using var db = CreateContext();
        var city = Guid.NewGuid();
        var alpha = ModerationShop.Create("Zulu", null, city, "Alpha"); alpha.SetLocation(new("Alpha street"));
        var zulu = ModerationShop.Create("Alpha", null, city, "Zulu"); zulu.SetLocation(new("Zulu street"));
        var missing = ModerationShop.Create("Middle", null, city, null);
        db.AddRange(zulu, missing, alpha);
        await db.SaveChangesAsync(Ct);
        var first = await Query(db, 1, 1, new() { SortBy = field, SortDirection = "asc" });
        var second = await Query(db, 2, 1, new() { SortBy = field, SortDirection = "asc" });
        var lastDescending = await Query(db, 3, 1, new() { SortBy = field, SortDirection = "desc" });
        Assert.Equal(alpha.Id, Assert.Single(first.Items).Id);
        Assert.Equal(zulu.Id, Assert.Single(second.Items).Id);
        Assert.Equal(missing.Id, Assert.Single(lastDescending.Items).Id);
    }

    [Theory]
    [InlineData("asc")]
    [InlineData("desc")]
    public async Task NameOrder_IsGlobalBeforePaging_AndStableForTies(string direction)
    {
        await using var db = CreateContext();
        var city = Guid.NewGuid();
        var shops = new[] { NewShop("Zulu", city), NewShop("Alpha", city), NewShop("Middle", city), NewShop("Alpha", city) };
        for (var index = 0; index < shops.Length; index++) shops[index].CreatedAtUtc = DateTime.UtcNow.AddDays(index - 10);
        db.AddRange(shops);
        await db.SaveChangesAsync(Ct);
        var expected = (direction == "asc" ? shops.OrderBy(s => s.Name) : shops.OrderByDescending(s => s.Name)).ThenBy(s => s.Id).Select(s => s.Id).ToArray();
        var actual = new List<Guid>();
        for (var page = 1; page <= shops.Length; page++)
        {
            var (items, total) = await Query(db, page, 1, new() { SortBy = "name", SortDirection = direction });
            Assert.Equal(shops.Length, total);
            actual.Add(Assert.Single(items).Id);
        }
        Assert.Equal(expected, actual);
    }

    [Fact]
    public async Task CombinedFilters_ConstrainCountAndRowsBeforePaging_WithoutLosingAuthorIsolation()
    {
        await using var db = CreateContext();
        var city = Guid.NewGuid();
        var author = Guid.NewGuid();
        var equipment = Guid.NewGuid(); var bean = Guid.NewGuid(); var roaster = Guid.NewGuid(); var method = Guid.NewGuid();
        var match = NewShop("Match", city, author);
        match.AddPriceRange(PriceRange.Moderate);
        match.AddCoffeeFocus(CoffeeFocus.Specialty);
        match.UpdateRelations([equipment], [bean], [roaster], [method]);
        match.AddPhoto("photo.jpg", "image/jpeg", "shops/match/photo", 10);
        var wrongCity = NewShop("Other city", Guid.NewGuid(), author);
        var wrongAuthor = NewShop("Other author", city, Guid.NewGuid());
        db.AddRange(match, wrongCity, wrongAuthor);
        await db.SaveChangesAsync(Ct);
        var (items, total) = await new QueryModerationShopRepository(db).GetPagedForReviewAsync(1, 1,
            ModerationStatus.Pending, null, CoffeeFocus.Specialty, author, Ct, new()
            {
                CityId = city, PriceRange = PriceRange.Moderate,
                EquipmentIds = [equipment], BeanIds = [bean], RoasterIds = [roaster], BrewMethodIds = [method],
                HasPhotos = true, MinCompleteness = 35, IsNew = true
            });
        Assert.Equal(1, total);
        Assert.Equal(match.Id, Assert.Single(items).Id);
    }

    [Fact]
    public async Task CompletenessOrderingAndMinimum_MatchMappedScoreIncludingMenuPhotos()
    {
        await using var db = CreateContext();
        var city = Guid.NewGuid();
        var empty = NewShop("Empty", city);
        var photo = NewShop("Photo", city);
        photo.AddPhoto("photo.jpg", "image/jpeg", "shops/photo/photo", 10);
        var richer = NewShop("Rich", city);
        richer.AddPhoto("photo.jpg", "image/jpeg", "shops/rich/photo", 10);
        richer.AttachMenuPhotos([("menu.jpg", "image/jpeg", "menus/rich/menu", 10)], DateTime.UtcNow);
        db.AddRange(empty, photo, richer);
        await db.SaveChangesAsync(Ct);
        var options = new ModerationShopListOptions { SortBy = "dataCompletenessScore", SortDirection = "desc", MinCompleteness = 15 };
        var (first, total) = await Query(db, 1, 1, options);
        var (second, _) = await Query(db, 2, 1, options);
        Assert.Equal(2, total);
        Assert.Equal(richer.Id, Assert.Single(first).Id);
        Assert.Equal(photo.Id, Assert.Single(second).Id);
        var mapper = MapsterConfiguration.CreateMapper(new MediaPublicUrlOptions { PublicEndpoint = "https://media.example.test" });
        Assert.Equal(30, mapper.Map<ModerationShopDto>(first[0]).DataCompletenessScore);
        Assert.Equal(richer.CreatedAtUtc, mapper.Map<ModerationShopDto>(first[0]).CreatedAtUtc);
    }

    [Theory]
    [InlineData("asc")]
    [InlineData("desc")]
    public async Task DistanceOrdering_UsesWholeListAndPutsMissingCoordinatesLast(string direction)
    {
        await using var db = CreateContext();
        var city = Guid.NewGuid();
        var close = NewShop("Close", city); close.SetLocation(new("Close street", 53.9001m, 27.5m));
        var far = NewShop("Far", city); far.SetLocation(new("Far street", 54.0m, 27.5m));
        var unknown = NewShop("Unknown", city);
        db.AddRange(unknown, far, close);
        await db.SaveChangesAsync(Ct);
        var options = new ModerationShopListOptions { SortBy = "distance", SortDirection = direction, Latitude = 53.9m, Longitude = 27.5m };
        var first = await Query(db, 1, 1, options);
        var second = await Query(db, 2, 1, options);
        var third = await Query(db, 3, 1, options);
        Assert.Equal(direction == "asc" ? close.Id : far.Id, Assert.Single(first.Items).Id);
        Assert.Equal(direction == "asc" ? far.Id : close.Id, Assert.Single(second.Items).Id);
        Assert.Equal(unknown.Id, Assert.Single(third.Items).Id);
        var radius = await Query(db, 1, 1, options with { RadiusKm = 3 });
        Assert.Equal(1, radius.TotalCount);
        Assert.Equal(close.Id, Assert.Single(radius.Items).Id);
    }

    [Fact]
    public async Task OpenNow_RequiresKnownHoursAndAnIntervalCoveringCurrentUtcTime()
    {
        await using var db = CreateContext();
        var city = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var open = NewShop("Open", city);
        open.UpdateSchedules([(now.DayOfWeek, false,
            new List<(TimeSpan, TimeSpan)> { (TimeSpan.Zero, TimeSpan.FromDays(1)) })]);
        var noSchedule = NewShop("Unknown hours", city);
        db.AddRange(open, noSchedule);
        await db.SaveChangesAsync(Ct);
        var (items, total) = await Query(db, 1, 1, new() { IsOpen = true });
        Assert.Equal(1, total);
        Assert.Equal(open.Id, Assert.Single(items).Id);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static ModerationDbContext CreateContext() => new(new DbContextOptionsBuilder<ModerationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private static ModerationShop NewShop(string name, Guid city, Guid? user = null)
    {
        var shop = ModerationShop.Create(name, user, city, "A description");
        shop.CreatedAtUtc = DateTime.UtcNow;
        return shop;
    }
    private static Task<(IReadOnlyList<ModerationShop> Items, int TotalCount)> Query(ModerationDbContext db, int page, int pageSize, ModerationShopListOptions options) =>
        new QueryModerationShopRepository(db).GetPagedForReviewAsync(page, pageSize, null, null, null, ct: Ct, options: options);
    [Fact]
    public async Task CoffeeWave_FilterExcludesUnknownAndAppliesBeforeCountAndPaging()
    {
        await using var db = CreateContext();
        var city = Guid.NewGuid();
        var all = Enumerable.Range(0, 27).Select(i =>
        {
            var shop = NewShop($"Cafe {i:D2}", city);
            shop.SetCoffeeWave(i < 4 ? null : i % 2 == 0 ? 2 : 3);
            return shop;
        }).ToArray();
        db.AddRange(all); await db.SaveChangesAsync(Ct);
        var expected = all.Where(s => s.CoffeeWave == 3).OrderBy(s => s.Name).Select(s => s.Id).ToArray();
        var actual = new List<Guid>();
        for (var page = 1; page <= 4; page++)
        {
            var result = await Query(db, page, 4, new() { CoffeeWave = 3, SortBy = "name", SortDirection = "asc" });
            Assert.Equal(expected.Length, result.TotalCount);
            Assert.All(result.Items, s => Assert.Equal(3, s.CoffeeWave));
            actual.AddRange(result.Items.Select(s => s.Id));
        }
        Assert.Equal(expected, actual);
        var unfiltered = await Query(db, 1, 100, new() { CoffeeWave = null });
        Assert.Equal(27, unfiltered.TotalCount);
        Assert.Equal(4, unfiltered.Items.Count(s => s.CoffeeWave is null));
    }

}
