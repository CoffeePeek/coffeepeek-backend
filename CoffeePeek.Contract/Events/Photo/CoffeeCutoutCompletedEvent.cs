using CoffeePeek.Shared.Kernel.Media;

namespace CoffeePeek.Contract.Events.Photo;

public sealed record CoffeeCutoutCompletedEvent(Guid JobId, Guid MediaPhotoId, string SourceKey,
    int RecipeVersion, string Status, string? StorageKey, int? Width, int? Height,
    double? QualityScore, string? FailureCode, DateTime UpdatedAtUtc)
{
    public bool IsValid()
    {
        var hash = CoffeeCutoutIdentity.SourceDigest(SourceKey);
        if (JobId == Guid.Empty || MediaPhotoId == Guid.Empty || hash is null || RecipeVersion < 1 ||
            UpdatedAtUtc == default || UpdatedAtUtc.Kind != DateTimeKind.Utc || FailureCode?.Length > 80 ||
            QualityScore is { } score && (!double.IsFinite(score) || score is < 0 or > 1)) return false;
        if (Status is "Fallback" or "Failed") return StorageKey is null && Width is null && Height is null;
        if (Status != "Ready" || Width is not (> 0 and <= 600) || Height is not (> 0 and <= 600) || QualityScore is null || StorageKey is null) return false;
        var prefix = $"coffees/cutouts/v{RecipeVersion}/{hash}/";
        return StorageKey.StartsWith(prefix, StringComparison.Ordinal) && StorageKey.EndsWith(".webp", StringComparison.Ordinal)
            && CoffeeCutoutIdentity.IsDigest(StorageKey[prefix.Length..^5]);
    }
}
