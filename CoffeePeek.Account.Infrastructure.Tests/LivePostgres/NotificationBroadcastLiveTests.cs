using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Persistence.Notifications;
using CoffeePeek.Testing;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Account.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class NotificationBroadcastLiveTests : IClassFixture<AccountLiveDatabase>
{
    private readonly AccountLiveDatabase fixture;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public NotificationBroadcastLiveTests(AccountLiveDatabase fixture)
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        this.fixture = fixture;
    }

    [Fact]
    public async Task ConcurrentRequestsAndWorkersCreateEachInboxEntryOnceAcrossBatchBoundary()
    {
        var broadcastId = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        await using (var db = fixture.Context(false))
        {
            var role = await db.Roles.SingleAsync(x => x.Name == "User", Ct);
            db.Users.AddRange(Enumerable.Range(0, 205).Select(i =>
                User.Register($"broadcast{i}@example.com", "Recipient" + i, "hash", role)));
            await db.SaveChangesAsync(Ct);
        }

        await Task.WhenAll(Enumerable.Range(0, 3).Select(async _ =>
        {
            await using var db = fixture.Context(false);
            await new PushNotificationStore(db, TimeProvider.System)
                .EnqueueBroadcastAsync(broadcastId, adminId, "News", "Our update", Ct);
        }));
        await Task.WhenAll(Enumerable.Range(0, 3).Select(async _ =>
        {
            await using var db = fixture.Context(false);
            await new PushNotificationStore(db, TimeProvider.System).QueueBroadcastBatchAsync(Ct);
        }));

        await using var verify = fixture.Context(false);
        var broadcast = Assert.Single(await verify.NotificationBroadcasts.ToArrayAsync(Ct));
        Assert.Equal(205, broadcast.TotalUsers);
        Assert.Equal(205, broadcast.QueuedUsers);
        Assert.NotNull(broadcast.CompletedAtUtc);
        Assert.Equal(205, await verify.PushNotifications.CountAsync(Ct));
        Assert.Equal(205, await verify.PushNotifications.Select(x => x.UserId).Distinct().CountAsync(Ct));
        Assert.False(await new PushNotificationStore(verify, TimeProvider.System).QueueBroadcastBatchAsync(Ct));
    }
}
