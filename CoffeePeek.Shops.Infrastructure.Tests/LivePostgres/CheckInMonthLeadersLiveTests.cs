using CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Persistance.Queries;
using CoffeePeek.Testing;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class CheckInMonthLeadersLiveTests : IClassFixture<ShopsLiveDatabase>
{
    private readonly ShopsLiveDatabase fixture;

    public CheckInMonthLeadersLiveTests(ShopsLiveDatabase fixture)
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        this.fixture = fixture;
    }

    [Fact]
    public async Task CountsDistinctUtcDaysOfAcceptedCheckInsInTheCurrentMonth()
    {
        var ct = TestContext.Current.CancellationToken;
        var (author, equal, ahead, noise, idle) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await using var db = fixture.Context(false);
        var city = new City("leaders-" + Guid.NewGuid().ToString("N"));
        var shop = ShopsLiveDatabase.NewShop("leaders", city.Id);
        var hidden = ShopsLiveDatabase.NewShop("leaders-hidden", city.Id);
        hidden.SetHidden(true);
        db.AddRange(city, shop, hidden);
        db.CheckIns.AddRange(
            // Two visits on the first UTC day and one in the last second of the month: two days.
            Accepted(author, shop, Utc(9, 1)), Accepted(author, shop, Utc(9, 1, 23)), Accepted(author, shop, Utc(9, 30, 23, 59, 59)),
            // The neighbouring months do not count.
            Accepted(author, shop, Utc(8, 31, 23, 59, 59)), Accepted(author, shop, Utc(10, 1)),
            Accepted(equal, shop, Utc(9, 2)), AcceptedHome(equal, Utc(9, 3)),
            Accepted(ahead, shop, Utc(9, 2)), Accepted(ahead, shop, Utc(9, 3)), AcceptedHome(ahead, Utc(9, 4)),
            // One accepted day; the pending, private, deleted and hidden-shop ones do not count.
            Accepted(noise, shop, Utc(9, 2)), Accepted(noise, hidden, Utc(9, 3)), Deleted(Accepted(noise, shop, Utc(9, 4))),
            CheckIn.CreateUnified(noise, shop.Id, "author", null, null, Utc(9, 5), CheckInVisibility.Public),
            CheckIn.CreateUnified(noise, shop.Id, "author", null, null, Utc(9, 6)));
        await db.SaveChangesAsync(ct);
        var reader = new CheckInMonthLeadersReader(db, new FixedTime(new DateTimeOffset(Utc(9, 30, 23, 59, 59))));

        var mine = await reader.ReadAsync(author, ct);
        Assert.Equal(2, mine.Days);
        Assert.Equal([ahead], mine.AheadUserIds);
        Assert.Equal(new[] { author, equal, ahead }.Order(), (await reader.ReadAsync(noise, ct)).AheadUserIds.Order());
        var none = await reader.ReadAsync(idle, ct);
        Assert.Equal(0, none.Days);
        Assert.Empty(none.AheadUserIds);
    }

    private static DateTime Utc(int month, int day, int hour = 0, int minute = 0, int second = 0) =>
        new(2025, month, day, hour, minute, second, DateTimeKind.Utc);

    private static CheckIn Accepted(Guid user, CoffeeShop shop, DateTime visit) =>
        Accept(CheckIn.CreateUnified(user, shop.Id, "author", null, null, visit, CheckInVisibility.Public));

    private static CheckIn AcceptedHome(Guid user, DateTime visit) => Accept(CheckIn.CreateHome(user, "author", "home", visit,
        DateOnly.FromDateTime(visit), null, null, null, null, null, null, visibility: CheckInVisibility.Public));

    private static CheckIn Accept(CheckIn row)
    {
        row.ApplyModerationDecision(row.ContentRevision, Guid.NewGuid(), 1, CheckInModerationState.Approved, null, DateTime.UtcNow);
        return row;
    }

    private static CheckIn Deleted(CheckIn row)
    {
        row.Delete();
        return row;
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider { public override DateTimeOffset GetUtcNow() => now; }
}
