using CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Entities;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Queries;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Infrastructure.Tests.Persistence;

public sealed class DistinctPublishedShopIdsTests
{
    [Fact]
    public async Task CountsDistinctVisibleShopsForTheAuthorWithoutRequiringARating()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new ShopsDbContext(new DbContextOptionsBuilder<ShopsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var author = Guid.NewGuid();
        var publishedAt = DateTime.UtcNow.AddDays(-1);
        var shops = Enumerable.Range(0, 7).Select(_ => new CoffeeShop(null, "Same brand", null,
            PriceRange.Moderate, Guid.NewGuid())).ToArray();
        foreach (var shop in shops)
            shop.SetLocation(Guid.NewGuid(), "Address", 53m, 27m);
        shops[6].SetHidden(true);
        db.Shops.AddRange(shops);

        CheckIn Visit(Guid shopId, Guid? actor = null, bool approve = true)
        {
            var checkIn = CheckIn.CreateUnified(actor ?? author, shopId, "author", "Espresso",
                null, publishedAt, CheckInVisibility.Public);
            if (approve)
                checkIn.ApplyModerationDecision(checkIn.ContentRevision, Guid.NewGuid(), 1,
                    CheckInModerationState.Approved, null, publishedAt);
            return checkIn;
        }

        var first = Visit(shops[0].Id);
        var repeat = Visit(shops[0].Id);
        var secondBranch = Visit(shops[1].Id);
        var privateVisit = Visit(shops[2].Id);
        privateVisit.ChangeVisibility(CheckInVisibility.Private);
        var deleted = Visit(shops[3].Id);
        deleted.Delete();
        var pendingEdit = Visit(shops[4].Id);
        pendingEdit.UpdateContent("New pending content", null);
        var pending = Visit(shops[5].Id, approve: false);
        var home = CheckIn.CreateHome(author, "author", "Home coffee", publishedAt,
            DateOnly.FromDateTime(publishedAt), "aeropress", null, "Custom beans", 18m, 120, 5,
            visibility: CheckInVisibility.Public);
        home.ApplyModerationDecision(home.ContentRevision, Guid.NewGuid(), 1,
            CheckInModerationState.Approved, null, publishedAt);
        db.CheckIns.AddRange(first, repeat, secondBranch, privateVisit, deleted, pendingEdit, pending, home,
            Visit(shops[5].Id, actor: Guid.NewGuid()), Visit(shops[6].Id), Visit(Guid.NewGuid()));
        await db.SaveChangesAsync(ct);

        var query = CheckInEligibility.DistinctPublishedShopIds(db, author);
        Assert.Equal(2, await query.CountAsync(ct));
        Assert.Contains(shops[0].Id, await query.ToArrayAsync(ct));
        Assert.Contains(shops[1].Id, await query.ToArrayAsync(ct));

        first.ChangeVisibility(CheckInVisibility.Private);
        await db.SaveChangesAsync(ct);
        Assert.Equal(2, await query.CountAsync(ct));
        repeat.Delete();
        await db.SaveChangesAsync(ct);
        Assert.Equal(shops[1].Id, await query.SingleAsync(ct));
        Assert.Equal(0, await CheckInEligibility.DistinctPublishedShopIds(db, Guid.NewGuid()).CountAsync(ct));
    }

    [Fact]
    public void DistinctEligibilityTranslatesToPostgreSql()
    {
        using var db = new ShopsDbContext(new DbContextOptionsBuilder<ShopsDbContext>()
            .UseNpgsql("Host=localhost;Database=test;Username=test;Password=test").Options);
        var sql = CheckInEligibility.DistinctPublishedShopIds(db, Guid.NewGuid()).ToQueryString();
        Assert.Contains("SELECT DISTINCT", sql);
        Assert.Contains("UserId", sql);
        Assert.Contains("FirstPublishedAtUtc", sql);
        Assert.Contains("ApprovedRevision", sql);
        Assert.Contains("IsHidden", sql);
        Assert.DoesNotContain("Rating", sql);
    }
}
