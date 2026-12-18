namespace CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate.TemporaryCovers;

/// <summary>Verified backend facts. Never bind this type from a request or infer "absent" from a missing URL.</summary>
public enum PermanentCoverEvidence { Unknown, Absent, Present }
public enum CoverReviewOutcome { Reject, StaleInventory, KeepPermanent, AlreadyApplied, Conflict, Suppressed, Attach }
public enum CoverReadChoice { Fallback, Permanent, Temporary }
public enum CoverEnd { Withdrawn, Superseded, Expired }

/// <summary>Immutable identity + publication terms; evidence IDs are opaque and non-public.</summary>
public sealed record CoverGrant(Guid ShopId, string BatchId, string Sha256, Guid AssetId, string RightsId,
    string SourceUrl, string Credit, DateTimeOffset ExpiresAt);

/// <summary>Loaded independently, by the trusted backend. Approval of a preview is NOT a rights grant.</summary>
public sealed record VerifiedCoverRights(string RightsId, Guid ShopId, string Sha256, string SourceUrl,
    string RequiredCredit, DateTimeOffset ValidUntil, bool WebAllowed, bool AppAllowed);

/// <summary>A receipt survives removal; replaying the old batch must never reactivate it.</summary>
public sealed record TemporaryCoverReceipt(CoverGrant Grant, CoverEnd? End = null)
{
    public TemporaryCoverReceipt EndOnce(CoverEnd reason) => End.HasValue ? this : this with { End = reason };
}

/// <summary>Pure decisions only. Attach is NOT an authorization to write outside a fenced Shops transaction.</summary>
public static class TemporaryCoverPolicy
{
    // previousInBatch is historical; current is the still-attached temporary cover, possibly from another batch.
    // The store must load these plus the permanent-cover predicate in the same transaction, keyed by shop ID.
    public static CoverReviewOutcome Review(Guid shopId, CoverGrant proposed, VerifiedCoverRights? rights,
        long reviewedRevision, long liveRevision, PermanentCoverEvidence permanent, TemporaryCoverReceipt? previousInBatch,
        TemporaryCoverReceipt? current, DateTimeOffset now)
    {
        if (shopId == Guid.Empty || proposed.ShopId != shopId || reviewedRevision < 0 || liveRevision < 0 ||
            !Valid(proposed, rights, now) || permanent is not (PermanentCoverEvidence.Present or PermanentCoverEvidence.Absent))
            return CoverReviewOutcome.Reject;
        if (permanent == PermanentCoverEvidence.Present) return CoverReviewOutcome.KeepPermanent;
        if (previousInBatch is not null)
        {
            if (previousInBatch.Grant != proposed) return CoverReviewOutcome.Conflict;
            // Do not resurrect if the historical receipt was ended, replaced or detached.
            if (previousInBatch.End.HasValue || current is null || current.End.HasValue || current.Grant != proposed)
                return CoverReviewOutcome.Suppressed;
            return CoverReviewOutcome.AlreadyApplied;
        }
        // A cover that has expired still needs a transactional tombstone before a distinct batch may replace it.
        if (current is not null) return CoverReviewOutcome.Conflict;
        if (liveRevision != reviewedRevision) return CoverReviewOutcome.StaleInventory;
        return CoverReviewOutcome.Attach;
    }

    // Rights are re-read; neither delayed expiry jobs nor cached manifest decisions can prolong exposure.
    public static CoverReadChoice Select(Guid shopId, PermanentCoverEvidence permanent, TemporaryCoverReceipt? current,
        VerifiedCoverRights? rights, DateTimeOffset now)
    {
        if (shopId == Guid.Empty) return CoverReadChoice.Fallback;
        if (permanent == PermanentCoverEvidence.Present) return CoverReadChoice.Permanent;
        if (permanent != PermanentCoverEvidence.Absent || current is null || current.End.HasValue ||
            current.Grant.ShopId != shopId || !Valid(current.Grant, rights, now))
            return CoverReadChoice.Fallback;
        return CoverReadChoice.Temporary;
    }

    private static bool Valid(CoverGrant g, VerifiedCoverRights? r, DateTimeOffset now) =>
        g.AssetId != Guid.Empty && !string.IsNullOrWhiteSpace(g.BatchId) && !string.IsNullOrWhiteSpace(g.RightsId) &&
        g.Sha256 is { Length: 64 } && g.Sha256.All(c => c is >= 'a' and <= 'f' or >= '0' and <= '9') &&
        Uri.TryCreate(g.SourceUrl, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.UserInfo.Length == 0 &&
        u.Query.Length == 0 && u.Fragment.Length == 0 &&
        g.Credit is not null && r is { WebAllowed: true, AppAllowed: true } &&
        r.RightsId == g.RightsId && r.ShopId == g.ShopId && r.Sha256 == g.Sha256 && r.SourceUrl == g.SourceUrl &&
        (r.RequiredCredit == string.Empty || r.RequiredCredit == g.Credit) && now < g.ExpiresAt && g.ExpiresAt <= r.ValidUntil;
}
