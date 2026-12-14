using System.Threading.RateLimiting;

namespace CoffeePeek.ShopsService.Controllers.Loyalty;

/// <summary>Distinct staff order actions with independent per-actor budgets.</summary>
public enum LoyaltyOrderAction { Quote, Confirm, Cancel }

/// <summary>Unpaid quotes and cancellations cannot exhaust paid confirmations.</summary>
public sealed class LoyaltyOrderRateLimits : IDisposable
{
    private readonly PartitionedRateLimiter<(Guid Actor, LoyaltyOrderAction Action)> limiter =
        PartitionedRateLimiter.Create<(Guid Actor, LoyaltyOrderAction Action), (Guid Actor, LoyaltyOrderAction Action)>(key =>
            RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 60,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));

    /// <summary>Returns zero on success or seconds until the next window.</summary>
    public int RetryAfter(Guid actor, LoyaltyOrderAction action)
    {
        using var lease = limiter.AttemptAcquire((actor, action));
        if (lease.IsAcquired) return 0;
        return lease.TryGetMetadata(MetadataName.RetryAfter, out var retry)
            ? Math.Max(1, (int)Math.Ceiling(retry.TotalSeconds)) : 60;
    }

    /// <inheritdoc />
    public void Dispose() => limiter.Dispose();
}
