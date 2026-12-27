using CoffeePeek.Account.Application.Features.Notifications;
using CoffeePeek.Account.Persistence.Notifications;
using CoffeePeek.Testing;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Account.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class StreakPushNotificationsLiveTests : IClassFixture<AccountLiveDatabase>
{
    private readonly AccountLiveDatabase fixture;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public StreakPushNotificationsLiveTests(AccountLiveDatabase fixture)
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        this.fixture = fixture;
    }

    [Fact]
    public async Task StreakClaimsAreExclusiveAndCheckInInvalidatesAnInFlightClaim()
    {
        var user = await fixture.RegisterAsync("Streak" + Guid.NewGuid().ToString("N")[..8], false, Ct);
        var installation = Guid.NewGuid();
        await using var registrationDb = fixture.Context(false);
        var registration = new PushNotificationStore(registrationDb, TimeProvider.System);
        await registration.RegisterDeviceWithStreakAsync(user, installation, Guid.NewGuid().ToString(),
            new StreakDeviceRegistration("android", "UTC", "en"), Ct);
        await using var a = fixture.Context(false);
        await using var b = fixture.Context(false);
        var first = new StreakDispatchStore(a, TimeProvider.System);
        var second = new StreakDispatchStore(b, TimeProvider.System);
        var claims = await Task.WhenAll(first.ClaimAsync(Ct), second.ClaimAsync(Ct));
        var claim = Assert.Single(claims.OfType<StreakDueDevice>());
        Assert.Equal(installation, claim.Id);
        await registration.RecordActivityAsync(user, DateTime.UtcNow, true, Ct);
        Assert.False(await first.IsCurrentAsync(claim, Ct));
        var afterCheckIn = await second.ClaimAsync(Ct);
        Assert.NotNull(afterCheckIn);
        Assert.NotEqual(claim.ClaimId, afterCheckIn.ClaimId);
        await second.CompleteAsync(afterCheckIn, new StreakDecision(StreakStage.Cancel, DateTimeOffset.UtcNow.AddDays(1),
            "2026-12-21", StreakStage.Cancel, null), Ct);
        Assert.Null(await first.ClaimAsync(Ct));
        await registration.SetPushEnabledAsync(user, false, Ct);
        await registration.RecordActivityAsync(user, DateTime.UtcNow, true, Ct);
        Assert.Null(await second.ClaimAsync(Ct));
    }

    [Fact]
    public async Task DeletedCheckInWakesTheReminderWithoutRecordingAVisitAndAnEndedActivityIsForgottenOnRetry()
    {
        var user = await fixture.RegisterAsync("Streak" + Guid.NewGuid().ToString("N")[..8], false, Ct);
        await using var db = fixture.Context(false);
        var notifications = new PushNotificationStore(db, TimeProvider.System);
        await notifications.RegisterDeviceWithStreakAsync(user, Guid.NewGuid(), Guid.NewGuid().ToString(),
            new StreakDeviceRegistration("ios", "UTC", "en", "aabb", "ccdd", "2026-12-21"), Ct);
        var store = new StreakDispatchStore(db, TimeProvider.System);
        await notifications.RecordActivityAsync(user, DateTime.UtcNow, true, Ct);
        var claim = Assert.IsType<StreakDueDevice>(await store.ClaimAsync(Ct));

        await store.RetryAsync(claim, TimeSpan.Zero, false, Ct);
        claim = Assert.IsType<StreakDueDevice>(await store.ClaimAsync(Ct));
        Assert.Equal("ccdd", claim.ActivityToken);
        await store.RetryAsync(claim, TimeSpan.Zero, true, Ct);
        claim = Assert.IsType<StreakDueDevice>(await store.ClaimAsync(Ct));
        Assert.Null(claim.ActivityToken);
        Assert.Null(claim.ActivityDate);

        await store.CompleteAsync(claim, new StreakDecision(StreakStage.Cancel, DateTimeOffset.UtcNow.AddDays(1), "2026-12-21", StreakStage.Cancel, null), Ct);
        Assert.Null(await store.ClaimAsync(Ct));
        var visited = (await db.NotificationPreferences.AsNoTracking().SingleAsync(p => p.UserId == user, Ct)).LastCheckInAtUtc;
        await notifications.RecalculateStreakAsync(user, Ct);
        Assert.Equal(user, (await store.ClaimAsync(Ct))?.UserId);
        Assert.Equal(visited, (await db.NotificationPreferences.AsNoTracking().SingleAsync(p => p.UserId == user, Ct)).LastCheckInAtUtc);
    }
}
