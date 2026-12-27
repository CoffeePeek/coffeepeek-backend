using System.Data.Common;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Persistence.Configuration;
using CoffeePeek.Account.Persistence.Notifications;
using CoffeePeek.Account.Persistence.Profiles;
using CoffeePeek.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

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

[Trait("Category", LivePostgresServer.Category)]
public sealed class NotificationBroadcastBatchLiveTests : IClassFixture<AccountLiveDatabase>
{
    private readonly AccountLiveDatabase fixture;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public NotificationBroadcastBatchLiveTests(AccountLiveDatabase fixture)
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        this.fixture = fixture;
    }

    [Fact]
    public async Task FullBatchUsesAConstantNumberOfCommandsAndRespectsSettingsAndBlocks()
    {
        Guid[] users;
        await using (var db = fixture.Context(false))
        {
            var role = await db.Roles.SingleAsync(x => x.Name == "User", Ct);
            var rows = Enumerable.Range(0, 200).Select(i => User.Register($"batch{i}@example.com", "Batch" + i, "hash", role)).ToArray();
            db.Users.AddRange(rows);
            await db.SaveChangesAsync(Ct);
            users = rows.Select(u => u.Id).ToArray();
            var store = new PushNotificationStore(db, TimeProvider.System);
            foreach (var id in users[..3]) await store.RegisterDeviceAsync(id, Guid.NewGuid(), "token-" + id, Ct);
            await store.SetPushEnabledAsync(users[0], false, Ct);
            await store.SetPreferencesAsync(users[1], new(Custom: false), Ct);
            await store.EnqueueBroadcastAsync(Guid.NewGuid(), Guid.NewGuid(), "News", "Our update", Ct);
        }

        // One recipient is being blocked: the batch waits for that lock and must then see the block.
        await using var blocking = fixture.Context(false);
        await using var block = await blocking.Database.BeginTransactionAsync(Ct);
        await ProfileRelationshipTransaction.LockUsersAsync(blocking, [users[5]], Ct);
        var counter = new CommandCounter();
        await using var worker = new AccountDbContext(new DbContextOptionsBuilder<AccountDbContext>()
            .UseNpgsql(fixture.ConnectionString).AddInterceptors(counter).Options);
        var batch = new PushNotificationStore(worker, TimeProvider.System).QueueBroadcastBatchAsync(Ct);
        await Task.Delay(500, Ct);
        Assert.False(batch.IsCompleted);
        await blocking.Users.Where(u => u.Id == users[5]).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsBlocked, true), Ct);
        await block.CommitAsync(Ct);

        Assert.True(await batch);
        Assert.InRange(counter.Count, 1, 25);
        await using var verify = fixture.Context(false);
        Assert.Equal(199, await verify.PushNotifications.CountAsync(Ct));
        Assert.False(await verify.PushNotifications.AnyAsync(n => n.UserId == users[5], Ct));
        Assert.Equal(users[2], Assert.Single(await verify.PushDeliveries.Select(d => d.Notification.UserId).ToArrayAsync(Ct)));

        // A worker that lost the cursor repeats the batch without duplicates.
        await verify.NotificationBroadcasts.ExecuteUpdateAsync(s => s.SetProperty(b => b.AfterUserId, (Guid?)null)
            .SetProperty(b => b.CompletedAtUtc, (DateTime?)null), Ct);
        Assert.True(await new PushNotificationStore(verify, TimeProvider.System).QueueBroadcastBatchAsync(Ct));
        Assert.Equal(199, await verify.PushNotifications.CountAsync(Ct));
        Assert.Equal(1, await verify.PushDeliveries.CountAsync(Ct));
    }

    private sealed class CommandCounter : DbCommandInterceptor
    {
        private int count;
        public int Count => count;

        public override InterceptionResult DataReaderDisposing(DbCommand command, DataReaderDisposingEventData eventData, InterceptionResult result)
        {
            Interlocked.Increment(ref count);
            return result;
        }

        public override ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref count);
            return ValueTask.FromResult(result);
        }
    }
}
