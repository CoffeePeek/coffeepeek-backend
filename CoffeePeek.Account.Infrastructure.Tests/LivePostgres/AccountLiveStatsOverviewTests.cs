using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Persistence.Configuration;
using CoffeePeek.Account.Persistence.Repositories;
using CoffeePeek.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CoffeePeek.Account.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class AccountLiveStatsOverviewTests : IClassFixture<AccountLiveDatabase>
{
    private readonly AccountLiveDatabase fixture;

    public AccountLiveStatsOverviewTests(AccountLiveDatabase fixture)
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        this.fixture = fixture;
    }

    [Fact]
    public async Task OverviewAggregatesInFourQueriesAndRetainsUtcDayBoundariesAcrossDst()
    {
        var ct = TestContext.Current.CancellationToken;
        var commands = new List<string>();
        var options = new DbContextOptionsBuilder<AccountDbContext>().UseNpgsql(fixture.ConnectionString)
            .LogTo(commands.Add, [RelationalEventId.CommandExecuted]).Options;
        await using var db = new AccountDbContext(options);
        await db.Database.OpenConnectionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SET TIME ZONE 'Europe/Kyiv'", ct);
        var role = await db.Roles.SingleAsync(r => r.Name == "User", ct);
        var registrationDay = new DateTime(2024, 3, 30, 0, 0, 0, DateTimeKind.Utc);
        var returned = User.Register("stats-returned@example.com", "stats_returned", "hash", role);
        returned.CreatedAtUtc = registrationDay.AddHours(23);
        AddSession(returned, registrationDay.AddDays(2).AddMilliseconds(-1));
        AddSession(returned, DateTime.UtcNow.AddHours(-1));
        returned.RevokeAllSessions();
        var late = User.Register("stats-late@example.com", "stats_late", "hash", role);
        late.CreatedAtUtc = registrationDay;
        AddSession(late, registrationDay.AddDays(2));
        AddSession(late, DateTime.UtcNow.AddDays(-3));
        late.SetBlocked(true);
        var external = User.CreateExternal("stats-external@example.com", "gOoGlEpRoViDeR", "stats-external");
        external.CreatedAtUtc = registrationDay;
        AddSession(external, DateTime.UtcNow.AddDays(-20));
        external.SetSoftDelete();
        db.Users.AddRange(returned, late, external);
        await db.SaveChangesAsync(ct);

        var repository = new AdminUserQueryRepository(db);
        var retention = await repository.BuildUserStatsQuery(registrationDay.AddDays(2)).SingleAsync(ct);
        Assert.Equal(3, retention.D1Eligible);
        Assert.Equal(1, retention.D1Returned);
        Assert.Equal(1, retention.AfterRegistrationReturned);

        commands.Clear();
        var stats = await repository.GetStatsAsync(ct);
        Assert.Equal(4, commands.Count);
        Assert.Equal(stats.TotalUsers, stats.ActiveUsers + stats.BlockedUsers + stats.DeletedUsers);
        Assert.Equal(stats.TotalUsers, stats.EmailUsers + stats.GoogleUsers + stats.AppleUsers + stats.OtherAuthUsers);
        Assert.Equal(1, stats.BlockedUsers);
        Assert.Equal(1, stats.DeletedUsers);
        Assert.Equal(1, stats.GoogleUsers);
        Assert.Equal(1, stats.EmailConfirmedUsers);
        Assert.Equal(1, stats.DailyActiveUsers);
        Assert.Equal(2, stats.WeeklyActiveUsers);
        Assert.Equal(3, stats.MonthlyActiveUsers);
    }

    private static void AddSession(User user, DateTime createdAtUtc)
    {
        user.AddSession(Guid.NewGuid().ToString("N"), TimeSpan.FromDays(-1), "device", "127.0.0.1");
        user.RefreshTokens.Last().CreatedAtUtc = createdAtUtc;
    }
}
