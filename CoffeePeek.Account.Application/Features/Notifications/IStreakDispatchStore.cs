namespace CoffeePeek.Account.Application.Features.Notifications;

public interface IStreakDispatchStore
{
    Task<StreakDueDevice?> ClaimAsync(CancellationToken ct);
    Task<bool> IsCurrentAsync(StreakDueDevice device, CancellationToken ct);
    Task CompleteAsync(StreakDueDevice device, StreakDecision decision, CancellationToken ct);
    Task RetryAsync(StreakDueDevice device, TimeSpan delay, bool activityEnded, CancellationToken ct);
}
