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

    [Fact]
    public async Task BatchReadsEveryAuthorOnceAndKeepsYesterdayStreakAlive()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new ShopsDbContext(new DbContextOptionsBuilder<ShopsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var now = new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
        Guid alive = Guid.NewGuid(), today = Guid.NewGuid(), broken = Guid.NewGuid(), none = Guid.NewGuid();
        db.CheckIns.AddRange(
            Shop(alive, now.AddDays(-1).UtcDateTime), Home(alive, now.AddDays(-2).UtcDateTime), Shop(alive, now.AddDays(-3).UtcDateTime),
            Home(today, now.UtcDateTime), Shop(today, now.AddDays(-2).UtcDateTime),
            Shop(broken, now.AddDays(-2).UtcDateTime), Home(broken, now.AddDays(-3).UtcDateTime));
        await db.SaveChangesAsync(ct);

        var streaks = await new CheckInStreakReader(db, new FixedTime(now)).ReadManyAsync([alive, today, broken, none, alive], TimeZoneInfo.Utc, ct);

        Assert.Equal(4, streaks.Count);
        Assert.Equal(3, streaks[alive].Days);
        Assert.False(streaks[alive].CheckedInToday);
        Assert.Equal(1, streaks[today].Days);
        Assert.Equal(0, streaks[broken].Days);
        Assert.Equal(0, streaks[none].Days);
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
