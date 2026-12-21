using CoffeePeek.Account.Application.Features.Notifications;
using CoffeePeek.Account.Infrastructure.Tests.Persistence;
using CoffeePeek.Account.Persistence.Notifications;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Account.Infrastructure.Tests.Notifications;

public sealed class PushDeviceStreakRegistrationTests
{
    [Fact]
    public async Task RepeatedRegistrationRetainsScheduleAndAccountTransferClearsPreviousActivity()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = ProfileSocialStoreTests.Db();
        var first = ProfileSocialStoreTests.NewUser("First");
        var second = ProfileSocialStoreTests.NewUser("Second");
        db.Users.AddRange(first, second);
        await db.SaveChangesAsync(ct);
        var now = new DateTimeOffset(2026, 12, 21, 20, 0, 0, TimeSpan.Zero);
        var store = new PushNotificationStore(db, new FixedTime(now));
        var installation = Guid.NewGuid();
        var registration = new StreakDeviceRegistration("ios", "Europe/Minsk", "ru", "aabb", "ccdd", "2026-12-21");
        await store.RegisterDeviceWithStreakAsync(first.Id, installation, "first", registration, ct);
        var device = await db.PushDevices.SingleAsync(ct);
        var revision = device.Revision;
        device.StreakLastStage = (int)StreakStage.Evening;
        device.StreakLastDay = "2026-12-21";
        device.StreakNextAtUtc = now.AddHours(3).UtcDateTime;
        await db.SaveChangesAsync(ct);
        await store.RegisterDeviceWithStreakAsync(first.Id, installation, "first", registration, ct);
        Assert.Equal(now.AddHours(3).UtcDateTime, device.StreakNextAtUtc);
        await store.RecordActivityAsync(first.Id, now.UtcDateTime, true, ct);
        Assert.Equal(now.UtcDateTime, device.StreakNextAtUtc);
        await store.RegisterDeviceWithStreakAsync(second.Id, installation, "second",
            registration with { ActivityToken = null, ActivityDate = null }, ct);
        Assert.NotEqual(revision, device.Revision);
        Assert.Equal(second.Id, device.UserId);
        Assert.Null(device.StreakActivityToken);
        Assert.Null(device.StreakLastDay);
        Assert.Equal(0, device.StreakLastStage);
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider { public override DateTimeOffset GetUtcNow() => now; }
}
