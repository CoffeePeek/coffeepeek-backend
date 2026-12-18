namespace CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate.TemporaryCovers;

/// <summary>Per-photo lineage. Only separately verified asset facts may reach this policy.</summary>
public sealed record TemporaryShopPhotoGrant(CoverGrant Grant, int Position, string Source);
public sealed record TemporaryShopPhotoRights(VerifiedCoverRights Rights, string Source);
public sealed record TemporaryShopPhotoSetReceipt(IReadOnlyList<TemporaryShopPhotoGrant> Photos, bool HasEnded);

/// <summary>One outcome for one complete café set; do not loop through the single-cover attach path.</summary>
public static class TemporaryShopPhotoSetPolicy
{
    public const string YandexMaps = "yandex_maps";

    // Live facts and receipts must be read under the same Shops write fence as gallery writers.
    // Count includes normal + attached imported photo references, not only the lead cover.
    public static CoverReviewOutcome ReviewYandexThree(Guid shopId, string batchId, string verifiedBranchUrl,
        IReadOnlyList<TemporaryShopPhotoGrant> photos, IReadOnlyDictionary<string, TemporaryShopPhotoRights> rightsById,
        bool isPublished, int? livePhotoCount, PermanentCoverEvidence permanent, long reviewedRevision, long liveRevision,
        TemporaryShopPhotoSetReceipt? previousInBatch, TemporaryShopPhotoSetReceipt? current, DateTimeOffset now)
    {
        if (shopId == Guid.Empty || !isPublished || livePhotoCount is null or < 0 ||
            reviewedRevision < 0 || liveRevision < 0 || string.IsNullOrWhiteSpace(batchId) ||
            !IsYandexBranch(verifiedBranchUrl) || permanent is not (PermanentCoverEvidence.Present or PermanentCoverEvidence.Absent) ||
            photos.Count != 3 || !photos.Select(photo => photo.Position).Order().SequenceEqual(new[] { 1, 2, 3 }) ||
            photos.Select(photo => photo.Grant.Sha256).Distinct(StringComparer.Ordinal).Count() != 3 ||
            photos.Select(photo => photo.Grant.AssetId).Distinct().Count() != 3)
            return CoverReviewOutcome.Reject;

        if (permanent == PermanentCoverEvidence.Present) return CoverReviewOutcome.KeepPermanent;

        foreach (var photo in photos)
        {
            var grant = photo.Grant;
            if (photo.Source != YandexMaps || grant.BatchId != batchId || !IsYandexBranch(grant.SourceUrl) ||
                !string.Equals(grant.SourceUrl.TrimEnd('/'), verifiedBranchUrl.TrimEnd('/'), StringComparison.Ordinal) ||
                string.IsNullOrWhiteSpace(grant.RightsId) || !rightsById.TryGetValue(grant.RightsId, out var verified) ||
                verified.Source != YandexMaps ||
                TemporaryCoverPolicy.Review(shopId, grant, verified.Rights, 0, 0, PermanentCoverEvidence.Absent,
                    null, null, now) != CoverReviewOutcome.Attach)
                return CoverReviewOutcome.Reject;
        }

        if (previousInBatch is not null)
        {
            if (!SameSet(previousInBatch.Photos, photos)) return CoverReviewOutcome.Conflict;
            if (previousInBatch.HasEnded || current is null || current.HasEnded || !SameSet(current.Photos, photos))
                return CoverReviewOutcome.Suppressed;
            return livePhotoCount == 3 ? CoverReviewOutcome.AlreadyApplied : CoverReviewOutcome.Conflict;
        }
        if (livePhotoCount != 0 || current is not null) return CoverReviewOutcome.Conflict;
        return liveRevision == reviewedRevision ? CoverReviewOutcome.Attach : CoverReviewOutcome.StaleInventory;
    }

    private static bool SameSet(IReadOnlyList<TemporaryShopPhotoGrant> left, IReadOnlyList<TemporaryShopPhotoGrant> right) =>
        left.OrderBy(photo => photo.Position).SequenceEqual(right.OrderBy(photo => photo.Position));

    private static bool IsYandexBranch(string raw) =>
        Uri.TryCreate(raw, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort &&
        u.UserInfo.Length == 0 && u.Query.Length == 0 && u.Fragment.Length == 0 &&
        u.Host is ("yandex.by" or "yandex.ru" or "yandex.com" or "www.yandex.by" or "www.yandex.ru" or "www.yandex.com") &&
        u.AbsolutePath.StartsWith("/maps/org/", StringComparison.Ordinal);
}
