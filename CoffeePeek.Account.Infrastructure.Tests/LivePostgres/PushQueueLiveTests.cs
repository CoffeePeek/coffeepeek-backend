using System.Collections.Concurrent;
using CoffeePeek.Account.Application.Features.Notifications;
using CoffeePeek.Account.Domain.Entities.Notifications;
using CoffeePeek.Account.Infrastructure.Notifications;
using CoffeePeek.Account.Persistence.Notifications;
using CoffeePeek.AccountService.Notifications;
using CoffeePeek.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace CoffeePeek.Account.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class PushQueueLiveTests(AccountLiveDatabase fixture) : IClassFixture<AccountLiveDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ExpiredDeliveriesDoNotDelayTheNextPushAndOnlyAnEmptyQueueWaits()
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        var clock = new RecordingClock();
        var user = await fixture.RegisterAsync("Queue" + Guid.NewGuid().ToString("N")[..8], false, Ct);
        Guid current;
        await using (var db = fixture.Context(false))
        {
            var store = new PushNotificationStore(db, clock);
            await store.RegisterDeviceAsync(user, Guid.NewGuid(), "queue-token", Ct);
            for (var i = 0; i < 100; i++) await store.EnqueueAsync(Notification(user, clock.Now.AddMinutes(1)), Ct);
            clock.Now = clock.Now.AddMinutes(2);
            var live = Notification(user, clock.Now.AddDays(1));
            current = live.Id;
            await store.EnqueueAsync(live, Ct);
        }

        var sent = new ConcurrentQueue<(Guid Id, int WaitsBefore)>();
        var sender = new Mock<IPushSender>();
        sender.Setup(x => x.SendAsync(It.IsAny<PushDispatch>(), It.IsAny<CancellationToken>()))
            .Callback((PushDispatch dispatch, CancellationToken _) => sent.Enqueue((dispatch.Notification.Id, clock.Waits.Count)))
            .ReturnsAsync(new PushSendResult.Accepted());
        await using var services = new ServiceCollection()
            .AddScoped(_ => fixture.Context(false))
            .AddScoped<IPushNotificationStore>(x => new PushNotificationStore(
                x.GetRequiredService<CoffeePeek.Account.Persistence.Configuration.AccountDbContext>(), clock))
            .AddSingleton(sender.Object).BuildServiceProvider();
        using var worker = new PushNotificationWorker(services.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Options.Options.Create(new PushNotificationOptions { Enabled = true }), NullLogger<PushNotificationWorker>.Instance, clock);
        await worker.StartAsync(Ct);
        await clock.FirstWait.WaitAsync(TimeSpan.FromSeconds(60), Ct);
        await worker.StopAsync(Ct);

        Assert.Equal((current, 0), Assert.Single(sent));
        Assert.Equal([TimeSpan.FromSeconds(5)], clock.Waits);
        await using var check = fixture.Context(false);
        Assert.Equal(100, await check.PushDeliveries.CountAsync(x => x.Outcome == "Skipped", Ct));
        Assert.Equal(1, await check.PushDeliveries.CountAsync(x => x.Outcome == "Accepted", Ct));
    }

    private static PushNotification Notification(Guid user, DateTime expires) => new()
    {
        Id = Guid.NewGuid(), UserId = user, Title = "Title", Body = "Body", Category = PushNotificationCategory.Custom,
        CreatedAtUtc = expires.AddMinutes(-1), ExpiresAtUtc = expires
    };

    /// <summary>Records every requested wait and never ends it, so the test sees the first pause of the worker.</summary>
    private sealed class RecordingClock : TimeProvider
    {
        private readonly TaskCompletionSource first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public DateTime Now { get; set; } = new(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);
        public ConcurrentQueue<TimeSpan> Waits { get; } = new();
        public Task FirstWait => first.Task;
        public override DateTimeOffset GetUtcNow() => new(Now);
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Waits.Enqueue(dueTime);
            first.TrySetResult();
            return new Mock<ITimer>().Object;
        }
    }
}
