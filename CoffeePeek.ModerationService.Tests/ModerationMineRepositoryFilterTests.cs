using CoffeePeek.Moderation.Domain.Aggregates;
using CoffeePeek.Moderation.Domain.Common.Enums;
using CoffeePeek.Moderation.Application.Features.Shop.GetAllModerationShops;
using CoffeePeek.Moderation.Application.Mapper;
using CoffeePeek.Shared.Kernel.Options;
using CoffeePeek.Testing;
using CoffeeShop.Moderation.Persistence.Configuration;
using CoffeeShop.Moderation.Persistence.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using ModerationReview = CoffeePeek.Moderation.Domain.Aggregates.ModerationReviewAggregate.ModerationReview;

namespace CoffeePeek.ModerationService.Tests;

/// <summary>
/// Guards the submitter filter behind GET */mine: a user must only ever see their own submissions,
/// and a null filter must keep the moderator view (everything) unchanged.
/// </summary>
public class ModerationMineRepositoryFilterTests
{
    private const string RejectReason = "Photos do not show the coffee bar";

    private static DbContextOptions<ModerationDbContext> NewOptions() =>
        new DbContextOptionsBuilder<ModerationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

    private static async Task Seed(DbContextOptions<ModerationDbContext> options, Action<ModerationDbContext> add)
    {
        await using var seed = new ModerationDbContext(options);
        add(seed);
        await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ShopGeocoding_AcceptsCorrectedRejectedAddress_ButNotPublishedOrStaleAddress()
    {
        var options = NewOptions();
        var shop = ModerationShop.Create("Cafe", null, Guid.NewGuid(), null);
        shop.SetLocation(new ModerationLocation("Corrected address"));
        shop.Reject("Old address was incorrect");
        await Seed(options, db => db.Add(shop));
        await using var db = new ModerationDbContext(options);
        var repository = new ModerationShopRepository(db);

        (await repository.GetAwaitingGeocodingCityIdAsync(shop.Id, "Corrected address", TestContext.Current.CancellationToken)).Should().Be(shop.CityId);
        (await repository.GetAwaitingGeocodingCityIdAsync(shop.Id, "Stale address", TestContext.Current.CancellationToken)).Should().BeNull();
        var tracked = await repository.GetByIdAsync(shop.Id, TestContext.Current.CancellationToken);
        tracked!.SetLocation(new ModerationLocation("Corrected address", 53, 27));
        tracked.Approve();
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        (await repository.GetAwaitingGeocodingCityIdAsync(shop.Id, "Corrected address", TestContext.Current.CancellationToken)).Should().BeNull();
    }

    [Fact]
    public async Task Roasters_FilteredByUser_ReturnOnlyThatUsersItems()
    {
        var options = NewOptions();
        var userA = Guid.NewGuid();
        var a1 = ModerationRoaster.Create("A one", userA, null);
        var a2 = ModerationRoaster.Create("A two", userA, null);
        await Seed(options, db => db.ModerationRoasters.AddRange(
            a1, a2,
            ModerationRoaster.Create("B one", Guid.NewGuid(), null),
            ModerationRoaster.Create("Anonymous", null, null)));

        await using var db = new ModerationDbContext(options);
        var (items, total) = await new QueryModerationRoasterRepository(db).GetPagedForReviewAsync(
            1, 20, null, userId: userA, ct: TestContext.Current.CancellationToken);

        total.Should().Be(2);
        items.Select(r => r.Id).Should().BeEquivalentTo([a1.Id, a2.Id]);
    }

    [Fact]
    public async Task Roasters_FilteredByUserAndStatus_ReturnOnlyMatchingItem()
    {
        var options = NewOptions();
        var userA = Guid.NewGuid();
        var rejected = ModerationRoaster.Create("A rejected", userA, null);
        rejected.Reject(RejectReason);
        await Seed(options, db => db.ModerationRoasters.AddRange(
            rejected,
            ModerationRoaster.Create("A pending", userA, null),
            ModerationRoaster.Create("B pending", Guid.NewGuid(), null)));

        await using var db = new ModerationDbContext(options);
        var (items, total) = await new QueryModerationRoasterRepository(db).GetPagedForReviewAsync(
            1, 20, ModerationStatus.Rejected, userId: userA, ct: TestContext.Current.CancellationToken);

        total.Should().Be(1);
        items.Should().ContainSingle().Which.Id.Should().Be(rejected.Id);
        items[0].RejectedReason.Should().Be(RejectReason);
    }

    [Fact]
    public async Task Roasters_WithoutUserFilter_ReturnEverything()
    {
        var options = NewOptions();
        var userA = Guid.NewGuid();
        await Seed(options, db => db.ModerationRoasters.AddRange(
            ModerationRoaster.Create("A one", userA, null),
            ModerationRoaster.Create("A two", userA, null),
            ModerationRoaster.Create("B one", Guid.NewGuid(), null),
            ModerationRoaster.Create("Anonymous", null, null)));

        await using var db = new ModerationDbContext(options);
        var (items, total) = await new QueryModerationRoasterRepository(db).GetPagedForReviewAsync(
            1, 20, null, ct: TestContext.Current.CancellationToken);

        total.Should().Be(4);
        items.Should().HaveCount(4);
    }

    [Fact]
    public async Task CheckIns_ModeratorAuthorFilter_ReturnsOnlyMatchingSnapshots()
    {
        var options = NewOptions();
        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();
        var a1 = NewReview(userA);
        var a2 = NewReview(userA);
        await Seed(options, db => db.ModerationReviews.AddRange(a1, a2, NewReview(userB)));

        await using var db = new ModerationDbContext(options);
        var (items, total) = await new QueryModerationReviewRepository(db).GetPagedAsync(
            1, 20, null, null, userId: userA, ct: TestContext.Current.CancellationToken);

        total.Should().Be(2);
        items.Select(r => r.Id).Should().BeEquivalentTo([a1.Id, a2.Id]);
    }

    [Fact]
    public async Task Shops_FilteredByUser_ReturnOnlyThatUsersItems()
    {
        var options = NewOptions();
        var userA = Guid.NewGuid();
        var a1 = ModerationShop.Create("A cafe", userA, Guid.NewGuid(), null);
        await Seed(options, db => db.ModerationShops.AddRange(
            a1,
            ModerationShop.Create("B cafe", Guid.NewGuid(), Guid.NewGuid(), null),
            ModerationShop.Create("Anonymous cafe", null, Guid.NewGuid(), null)));

        await using var db = new ModerationDbContext(options);
        var (items, total) = await new QueryModerationShopRepository(db).GetPagedForReviewAsync(
            1, 20, null, null, null, userId: userA, ct: TestContext.Current.CancellationToken);

        total.Should().Be(1);
        items.Should().ContainSingle().Which.Id.Should().Be(a1.Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OutOfRangePageDoesNotWrapToAnEarlierPage(bool postgres)
    {
        if (!postgres)
        {
            await AssertOutOfRangePageAsync(NewOptions());
            return;
        }

        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        var ct = TestContext.Current.CancellationToken;
        var connection = await LivePostgresServer.CreateDatabaseAsync("moderationpagination", ct);
        try
        {
            var options = new DbContextOptionsBuilder<ModerationDbContext>().UseNpgsql(connection).Options;
            await using var db = new ModerationDbContext(options);
            await db.Database.MigrateAsync(ct);
            await AssertOutOfRangePageAsync(options);
        }
        finally { await LivePostgresServer.DropDatabaseAsync(connection); }
    }

    private static async Task AssertOutOfRangePageAsync(DbContextOptions<ModerationDbContext> options)
    {
        var user = Guid.NewGuid();
        await Seed(options, db =>
        {
            db.ModerationShops.AddRange(Enumerable.Range(1, 5)
                .Select(index => ModerationShop.Create($"Cafe {index}", user, Guid.NewGuid(), null)));
            db.ModerationRoasters.AddRange(Enumerable.Range(1, 5)
                .Select(index => ModerationRoaster.Create($"Roaster {index}", user, null)));
            db.ModerationReviews.AddRange(Enumerable.Range(1, 5).Select(_ => NewReview(user)));
        });
        await using var db = new ModerationDbContext(options);
        var ct = TestContext.Current.CancellationToken;
        const int page = 214748366;
        const int pageSize = 20;
        var shops = await new QueryModerationShopRepository(db).GetPagedForReviewAsync(page, pageSize, null, null, null, user, ct);
        var roasters = await new QueryModerationRoasterRepository(db).GetPagedForReviewAsync(page, pageSize, null, user, ct);
        var reviews = await new QueryModerationReviewRepository(db).GetPagedAsync(page, pageSize, null, null, user, ct);
        Assert.Empty(shops.Items);
        Assert.Empty(roasters.Items);
        Assert.Empty(reviews.Items);
        Assert.Equal(5, shops.TotalCount);
        Assert.Equal(5, roasters.TotalCount);
        Assert.Equal(5, reviews.TotalCount);
    }

    [Fact]
    public async Task Shops_ReviewList_ReadsAndMapsSubmissionWithMenuAndCollections()
    {
        var options = NewOptions();
        var shop = ModerationShop.Create("Cafe", null, Guid.NewGuid(), null);
        shop.SetLocation(new ModerationLocation("Main street 1"));
        shop.UpdateSchedules([(DayOfWeek.Monday, false,
            new List<(TimeSpan OpenTime, TimeSpan CloseTime)> { (TimeSpan.FromHours(9), TimeSpan.FromHours(18)) })]);
        shop.UpdateRelations([Guid.NewGuid()], [], [], []);
        shop.AttachMenuPhotos([("menu.jpg", "image/jpeg", "menus/a", 10)], DateTime.UtcNow);
        await Seed(options, db => db.ModerationShops.Add(shop));

        await using var db = new ModerationDbContext(options);
        var result = await GetAllModerationShopsHandler.Handle(new GetAllModerationShopsQuery(PageSize: 15),
            new QueryModerationShopRepository(db),
            MapsterConfiguration.CreateMapper(new MediaPublicUrlOptions { PublicEndpoint = "https://media.example.test" }),
            TestContext.Current.CancellationToken);

        result.Data!.ModerationShops.Should().ContainSingle().Which.Menu!.Photos.Should().ContainSingle();
        result.Data.ModerationShops[0].Schedules.Should().ContainSingle().Which.Intervals.Should().ContainSingle();

        await using var editDb = new ModerationDbContext(options);
        var tracked = await new ModerationShopRepository(editDb).GetByIdAsync(shop.Id, TestContext.Current.CancellationToken);
        tracked!.Schedules.Should().ContainSingle().Which.Intervals.Should().ContainSingle();
    }

    private static ModerationReview NewReview(Guid userId) =>
        ModerationReview.CreateCheckInSnapshot(Guid.NewGuid(), 1,
            userId, Guid.NewGuid(), "user", "A complete check-in comment",
            4, 4, 4, null, DateTime.UtcNow, []);
}
