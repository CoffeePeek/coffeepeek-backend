using CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate;
using CoffeePeek.Shops.Domain.Entities;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Queries;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Infrastructure.Tests.Persistence;

public sealed class CheckInStreakReaderTests
{
    [Fact]
    public async Task CountsHomeAndShopOncePerCreationDayAndStopsAtDeletedOrMissingDay()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new ShopsDbContext(new DbContextOptionsBuilder<ShopsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var user = Guid.NewGuid();
        var now = new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
        var first = Shop(user, now.AddDays(-1).UtcDateTime);
        var second = Home(user, now.AddDays(-2).UtcDateTime);
        var duplicate = Home(user, now.AddDays(-1).UtcDateTime);
        var deleted = Shop(user, now.AddDays(-3).UtcDateTime); deleted.Delete();
        db.CheckIns.AddRange(first, second, duplicate, deleted, Shop(user, now.AddDays(-4).UtcDateTime), Home(Guid.NewGuid(), now.UtcDateTime));
        await db.SaveChangesAsync(ct);
        var reader = new CheckInStreakReader(db, new FixedTime(now));
        var pending = await reader.ReadAsync(user, "Europe/Minsk", ct);
        Assert.Equal(2, pending.Days);
        Assert.False(pending.CheckedInToday);
        db.CheckIns.Add(Home(user, now.UtcDateTime));
        await db.SaveChangesAsync(ct);
        var completed = await reader.ReadAsync(user, "Europe/Minsk", ct);
        Assert.Equal(3, completed.Days);
        Assert.True(completed.CheckedInToday);
        Assert.Equal("2026-12-21", completed.LocalDate);
    }

    [Fact]
    public async Task LocalMidnightAndFutureRecordsRespectTimeZone()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new ShopsDbContext(new DbContextOptionsBuilder<ShopsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var user = Guid.NewGuid();
        var now = new DateTimeOffset(2026, 12, 21, 22, 30, 0, TimeSpan.Zero);
        db.CheckIns.AddRange(Shop(user, now.AddHours(-2).UtcDateTime), Home(user, now.AddMinutes(10).UtcDateTime));
        await db.SaveChangesAsync(ct);
        var state = await new CheckInStreakReader(db, new FixedTime(now)).ReadAsync(user, "Europe/Minsk", ct);
        Assert.Equal("2026-12-22", state.LocalDate);
        Assert.False(state.CheckedInToday);
        Assert.Equal(1, state.Days);
    }

    private static CheckIn Shop(Guid user, DateTime created)
    {
        var c = CheckIn.CreateUnified(user, Guid.NewGuid(), "author", "visit", Rating.Create(4,4,4), created.AddDays(-10));
        c.CreatedAtUtc = created;
        return c;
    }

    private static CheckIn Home(Guid user, DateTime created)
    {
        var c = CheckIn.CreateHome(user, "author", null, created.AddDays(-10), DateOnly.FromDateTime(created.AddDays(-10)),
            null, null, null, null, null, null);
        c.CreatedAtUtc = created;
        return c;
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider { public override DateTimeOffset GetUtcNow() => now; }
}
