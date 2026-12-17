using CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Entities;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Queries;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Infrastructure.Tests.Persistence;

public sealed class AdminUserActivitySourceReaderTests
{
    [Fact]
    public async Task UsesCreationWindowIncludesPrivateHomesAndUnapprovedVisitsButNotDeleted()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new ShopsDbContext(new DbContextOptionsBuilder<ShopsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var user = Guid.NewGuid(); var shopId = Guid.NewGuid();
        var from = DateTime.Parse("2026-10-05T00:00:00Z").ToUniversalTime(); var to = from.AddDays(7);
        CheckIn Home(DateTime created) {
            var c = CheckIn.CreateHome(user, "author", "Home coffee", from.AddDays(-20), DateOnly.FromDateTime(from.AddDays(-20)),
                null, null, "Test beans", null, null, null); c.CreatedAtUtc = created; return c; }
        CheckIn Shop(DateTime created, bool rejected = false) {
            var c = CheckIn.CreateUnified(user, shopId, "author", "Visit", Rating.Create(4,4,4), from.AddDays(-15), CheckInVisibility.Public);
            if (rejected) c.ApplyModerationDecision(1, Guid.NewGuid(), 1, CheckInModerationState.Rejected, "test", from);
            c.CreatedAtUtc = created; return c; }
        var removed = Home(from.AddDays(1)); removed.Delete();
        db.CheckIns.AddRange(Home(from), Home(to.AddTicks(-1)), Home(from.AddTicks(-1)), Home(to), removed, Shop(from), Shop(from.AddDays(2), true));
        var added = new CoffeeShop(user, "Added cafe", null, PriceRange.Moderate, Guid.NewGuid()) { CreatedAtUtc = from };
        var old = new CoffeeShop(user, "Old cafe", null, PriceRange.Moderate, Guid.NewGuid()) { CreatedAtUtc = from.AddTicks(-1) };
        db.Shops.AddRange(added, old);
        var edit = AppliedShopChangeRequest.Create(Guid.NewGuid(), shopId, Guid.NewGuid(), from);
        db.AppliedShopChangeRequests.AddRange(edit, AppliedShopChangeRequest.Create(Guid.NewGuid(), shopId, Guid.NewGuid(), to));
        await db.SaveChangesAsync(ct);
        var source = await new AdminUserActivitySourceReader(db).ReadAsync(from, to, ct);
        var activity = Assert.Single(source.Users);
        Assert.Equal(user, activity.UserId); Assert.Equal(2, activity.HomeCheckIns); Assert.Equal(2, activity.ShopCheckIns); Assert.Equal(1, activity.AddedShops);
        Assert.Equal(new[] { edit.Id }, source.AppliedEditIds);
        var all = await new AdminUserActivitySourceReader(db).ReadAsync(null, to, ct);
        Assert.Equal(3, Assert.Single(all.Users).HomeCheckIns); Assert.Equal(2, Assert.Single(all.Users).AddedShops);
    }
}
