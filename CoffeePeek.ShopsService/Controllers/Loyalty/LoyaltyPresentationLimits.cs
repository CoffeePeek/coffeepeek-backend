using System.Threading.RateLimiting;

namespace CoffeePeek.ShopsService.Controllers.Loyalty;

/// <summary>Per-instance, authenticated-actor limits. Never partition by the untrusted QR value.</summary>
public sealed class LoyaltyPresentationLimits : IDisposable
{
    private readonly PartitionedRateLimiter<(Guid Actor, bool Issue)> limiter =
        PartitionedRateLimiter.Create<(Guid Actor, bool Issue), (Guid Actor, bool Issue)>(key =>
            RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = key.Issue ? 10 : 60,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));

    /// <summary>Returns zero on success or seconds until the next window.</summary>
    public int RetryAfter(Guid actor, bool issue)
    {
        using var lease = limiter.AttemptAcquire((actor, issue));
        if (lease.IsAcquired) return 0;
        return lease.TryGetMetadata(MetadataName.RetryAfter, out var retry)
            ? Math.Max(1, (int)Math.Ceiling(retry.TotalSeconds)) : 60;
    }

    /// <inheritdoc />
    public void Dispose() => limiter.Dispose();
}
