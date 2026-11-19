using CoffeePeek.Account.Infrastructure.Tests.Persistence;
using CoffeePeek.Account.Persistence.Notifications;
using CoffeePeek.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Account.Infrastructure.Tests.Notifications;

public sealed class NotificationBroadcastTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task BroadcastPersistsAcrossBatchesAndRetriesWithoutDuplicateMessages()
    {
        await using var db = ProfileSocialStoreTests.Db();
        var users = Enumerable.Range(0, 205).Select(i => ProfileSocialStoreTests.NewUser("Recipient" + i)).ToArray();
        var blocked = ProfileSocialStoreTests.NewUser("Blocked");
        blocked.SetBlocked(true);
        db.Users.AddRange(users);
        db.Users.Add(blocked);
        await db.SaveChangesAsync(Ct);
        var store = new PushNotificationStore(db, TimeProvider.System);
        await store.RegisterDeviceAsync(users[0].Id, Guid.NewGuid(), "registered-device", Ct);
        await store.RegisterDeviceAsync(users[1].Id, Guid.NewGuid(), "disabled-device", Ct);
        await store.SetPushEnabledAsync(users[1].Id, false, Ct);
        var audience = await store.GetBroadcastAudienceAsync(Ct);
        Assert.Equal(205, audience.Users);
        Assert.Equal(1, audience.PushUsers);
        var id = Guid.NewGuid();
        var admin = Guid.NewGuid();
        var queued = await store.EnqueueBroadcastAsync(id, admin, "News", "Our update", Ct);
        Assert.Equal(205, queued.TotalUsers);
        Assert.Equal(queued, await store.EnqueueBroadcastAsync(id, admin, "News", "Our update", Ct));
        await Assert.ThrowsAsync<ConflictException>(() =>
            store.EnqueueBroadcastAsync(id, admin, "Changed", "Our update", Ct));

        Assert.True(await store.QueueBroadcastBatchAsync(Ct));
        Assert.Equal(200, await db.PushNotifications.CountAsync(Ct));
        Assert.Null(Assert.Single(await store.GetBroadcastsAsync(Ct)).CompletedAtUtc);
        var lateUser = ProfileSocialStoreTests.NewUser("JoinedAfterBroadcast");
        lateUser.CreatedAtUtc = queued.CreatedAtUtc.AddSeconds(1);
        db.Users.Add(lateUser);
        await db.SaveChangesAsync(Ct);

        // New store/scope resumes from the persisted cursor.
        var resumed = new PushNotificationStore(db, TimeProvider.System);
        Assert.True(await resumed.QueueBroadcastBatchAsync(Ct));
        Assert.False(await resumed.QueueBroadcastBatchAsync(Ct));
        Assert.Equal(205, await db.PushNotifications.CountAsync(Ct));
        Assert.Equal(205, await db.PushNotifications.Select(x => x.UserId).Distinct().CountAsync(Ct));
        Assert.Equal(1, await db.PushDeliveries.CountAsync(Ct));
        Assert.False(await db.PushNotifications.AnyAsync(x => x.UserId == blocked.Id || x.UserId == lateUser.Id, Ct));
        var completed = Assert.Single(await resumed.GetBroadcastsAsync(Ct));
        Assert.Equal(205, completed.QueuedUsers);
        Assert.NotNull(completed.CompletedAtUtc);
        await store.EnqueueBroadcastAsync(id, admin, "News", "Our update", Ct);
        Assert.False(await store.QueueBroadcastBatchAsync(Ct));
        Assert.Equal(205, await db.PushNotifications.CountAsync(Ct));
    }

    [Fact]
    public async Task BroadcastSkipsRecipientsDisabledAfterCreation()
    {
        await using var db = ProfileSocialStoreTests.Db();
        var user = ProfileSocialStoreTests.NewUser("Recipient");
        db.Users.Add(user);
        await db.SaveChangesAsync(Ct);
        var store = new PushNotificationStore(db, TimeProvider.System);
        await store.EnqueueBroadcastAsync(Guid.NewGuid(), Guid.NewGuid(), "Title", "Body", Ct);
        user.SetSoftDelete();
        await db.SaveChangesAsync(Ct);
        await store.QueueBroadcastBatchAsync(Ct);
        Assert.Empty(await db.PushNotifications.ToArrayAsync(Ct));
        Assert.NotNull(Assert.Single(await store.GetBroadcastsAsync(Ct)).CompletedAtUtc);
    }
}
