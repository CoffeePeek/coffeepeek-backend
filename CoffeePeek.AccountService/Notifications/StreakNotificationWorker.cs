using CoffeePeek.Account.Application.Features.Notifications;
using CoffeePeek.Account.Infrastructure.Notifications;
using Microsoft.Extensions.Options;

namespace CoffeePeek.AccountService.Notifications;

public sealed class StreakNotificationWorker(IServiceScopeFactory scopes, IOptions<PushNotificationOptions> options,
    TimeProvider time, ILogger<StreakNotificationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (options.Value.Enabled && options.Value.StreakEnabled && await ProcessAsync(stoppingToken)) continue;
                await Task.Delay(TimeSpan.FromSeconds(15), time, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogWarning("Streak dispatch failed ({ErrorType}); the claim expires automatically", ex.GetType().Name);
                await Task.Delay(TimeSpan.FromSeconds(15), time, stoppingToken);
            }
        }
    }

    private async Task<bool> ProcessAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IStreakDispatchStore>();
        var device = await store.ClaimAsync(ct);
        if (device is null) return false;
        var state = await scope.ServiceProvider.GetRequiredService<IStreakSnapshotClient>().ReadAsync(device.UserId, device.TimeZone, ct);
        var decision = StreakSchedule.Decide(device, state, time.GetUtcNow());
        if (!await store.IsCurrentAsync(device, ct)) return true;
        if (decision.Send != StreakStage.None)
        {
            var result = await scope.ServiceProvider.GetRequiredService<IStreakPushSender>().SendAsync(device, decision.Send, state, ct);
            if (result.Retry)
            {
                if (result.EndedActivity) logger.LogWarning("Live Activity ended, but clearing the old streak notification failed; only that part will be retried");
                await store.RetryAsync(device, TimeSpan.FromMinutes(1), result.EndedActivity, ct);
                return true;
            }
            if (result.StartedActivity) decision = decision with { StartedActivityDay = state.LocalDate };
        }
        await store.CompleteAsync(device, decision, ct);
        return true;
    }
}
