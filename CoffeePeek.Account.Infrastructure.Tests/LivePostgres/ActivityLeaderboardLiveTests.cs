using CoffeePeek.Account.Application.Features.Admin.Users;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Persistence.Profiles;
using CoffeePeek.Account.Persistence.Repositories;
using CoffeePeek.Shared.Kernel.Options;
using CoffeePeek.Testing;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Moq;

using AdminUserActivityCounts = CoffeePeek.Account.Domain.Entities.UserAggregate.AdminUserActivityCounts;

namespace CoffeePeek.Account.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class ActivityLeaderboardLiveTests : IClassFixture<AccountLiveDatabase>
{
    private readonly AccountLiveDatabase fixture;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ActivityLeaderboardLiveTests(AccountLiveDatabase fixture)
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        this.fixture = fixture;
    }

    [Fact]
    public async Task RanksPeopleOfACyrillicCityWithRoastersAndBlocks()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var city = "Минск-" + suffix;
        var first = await fixture.RegisterAsync("BoardFirst" + suffix, true, Ct);
        var viewer = await fixture.RegisterAsync("BoardViewer" + suffix, true, Ct);
        var stranger = await fixture.RegisterAsync("BoardOther" + suffix, true, Ct);
        var roaster = Guid.NewGuid();
        await using var db = fixture.Context();
        (await db.Users.SingleAsync(u => u.Id == first, Ct)).UpdateDetails(city.ToUpperInvariant(), null, null, null);
        (await db.Users.SingleAsync(u => u.Id == viewer, Ct)).UpdateDetails(city, null, null, null);
        db.UserRoasterCredits.Add(new UserRoasterCredit(roaster, first));
        await db.SaveChangesAsync(Ct);
        var activity = new Mock<IAdminUserActivityClient>();
        activity.Setup(a => a.GetPublicAsync(It.IsAny<AdminUserActivityPeriod>(), Ct)).ReturnsAsync(new AdminUserActivitySnapshot(
            new Dictionary<Guid, AdminUserActivityCounts> { [first] = new(ShopCheckIns: 1), [viewer] = new(Edits: 1), [stranger] = new(9) }, [roaster]));
        var media = Microsoft.Extensions.Options.Options.Create(new MediaPublicUrlOptions());
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var reader = new ActivityLeaderboardReader(db, activity.Object, new AdminUserQueryRepository(db),
            new UserBlockStore(db, media), cache, media, TimeProvider.System);

        var board = await reader.ReadAsync("month", city.ToLowerInvariant(), viewer, Ct);
        board.Items.Select(i => (i.Rank, i.UserName, i.Actions, i.Additions))
            .Should().Equal((1, "BoardFirst" + suffix, 2, 1), (2, "BoardViewer" + suffix, 1, 0));
        board.Me!.Rank.Should().Be(2);
        (await reader.ReadAsync("month", null, null, Ct)).Items[0].UserName.Should().Be("BoardOther" + suffix);

        db.UserBlocks.Add(new UserBlock(first, viewer));
        await db.SaveChangesAsync(Ct);
        (await reader.ReadAsync("month", city, viewer, Ct)).Items.Select(i => i.Rank).Should().Equal(2);
    }
}
