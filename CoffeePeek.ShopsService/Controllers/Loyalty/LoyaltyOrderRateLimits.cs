using System.Threading.RateLimiting;

namespace CoffeePeek.ShopsService.Controllers.Loyalty;

/// <summary>Separate actor budgets so cancelling a basket cannot exhaust paid confirmations.</summary>
public sealed class LoyaltyOrderRateLimits : IDisposable
{
    private readonly PartitionedRateLimiter<(Guid Actor, bool Confirm)> limiter =
        PartitionedRateLimiter.Create<(Guid Actor, bool Confirm), (Guid Actor, bool Confirm)>(key =>
            RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 60,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));

    /// <summary>Returns zero on success or seconds until the next window.</summary>
    public int RetryAfter(Guid actor, bool confirm)
    {
        using var lease = limiter.AttemptAcquire((actor, confirm));
        if (lease.IsAcquired) return 0;
        return lease.TryGetMetadata(MetadataName.RetryAfter, out var retry)
            ? Math.Max(1, (int)Math.Ceiling(retry.TotalSeconds)) : 60;
    }

    /// <inheritdoc />
    public void Dispose() => limiter.Dispose();
}
