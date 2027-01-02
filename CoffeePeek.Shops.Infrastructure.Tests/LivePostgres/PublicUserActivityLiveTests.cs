using CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Persistance.Queries;
using CoffeePeek.Testing;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class PublicUserActivityLiveTests : IClassFixture<ShopsLiveDatabase>
{
    private readonly ShopsLiveDatabase fixture;

    public PublicUserActivityLiveTests(ShopsLiveDatabase fixture)
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        this.fixture = fixture;
    }

    [Fact]
    public async Task CountsWhatEveryoneCanSeeInsideThePeriod()
    {
        var ct = TestContext.Current.CancellationToken;
        var (author, hiddenOnly) = (Guid.NewGuid(), Guid.NewGuid());
        var (from, to) = (Utc(9, 1), Utc(10, 1));
        await using var db = fixture.Context(false);
        var city = new City("activity-" + Guid.NewGuid().ToString("N"));
        CoffeeShop Shop(Guid creator, bool isHidden = false)
        {
            var shop = new CoffeeShop(creator, "activity", null, PriceRange.Moderate, Guid.NewGuid());
            shop.SetDraftLocation(city.Id, "activity address");
            shop.SetHidden(isHidden);
            return shop;
        }
        var (shop, later, hidden) = (Shop(author), Shop(author), Shop(hiddenOnly, isHidden: true));
        db.AddRange(city, shop, later, hidden);
        db.CheckIns.AddRange(
            // The visit date decides, and both edges follow [from, to).
            Accepted(author, shop, from), Accepted(author, shop, from), Accepted(author, shop, to.AddTicks(-10)), AcceptedHome(author, Utc(9, 3)),
            Accepted(author, shop, from.AddTicks(-10)), Accepted(author, shop, to),
            // Pending, private, deleted and hidden-shop check-ins are not public.
            CheckIn.CreateUnified(hiddenOnly, shop.Id, "author", null, null, Utc(9, 5), CheckInVisibility.Public),
            CheckIn.CreateUnified(hiddenOnly, shop.Id, "author", null, null, Utc(9, 6)),
            Accepted(hiddenOnly, hidden, Utc(9, 3)), Deleted(Accepted(hiddenOnly, shop, Utc(9, 4))));
        await db.SaveChangesAsync(ct);
        // Saving stamps the creation time, so the publication dates are set afterwards.
        foreach (var (id, created) in new[] { (shop.Id, from), (hidden.Id, from), (later.Id, to) })
            await db.Shops.Where(s => s.Id == id).ExecuteUpdateAsync(u => u.SetProperty(s => s.CreatedAtUtc, created), ct);

        var source = await new AdminUserActivitySourceReader(db).ReadPublicAsync(from, to, ct);

        Assert.Equal(new(author, 1, 3, 1), source.Users.Single(u => u.UserId == author));
        Assert.DoesNotContain(source.Users, u => u.UserId == hiddenOnly);
        var all = await new AdminUserActivitySourceReader(db).ReadPublicAsync(null, Utc(11, 1), ct);
        Assert.Equal(new(author, 1, 5, 2), all.Users.Single(u => u.UserId == author));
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
}
