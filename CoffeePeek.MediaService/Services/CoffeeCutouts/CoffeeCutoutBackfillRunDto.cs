using CoffeePeek.MediaService.Data;

namespace CoffeePeek.MediaService.Services.CoffeeCutouts;

public sealed record CoffeeCutoutBackfillRunDto(
    Guid Id,
    int RecipeVersion,
    int BatchSize,
    bool Paused,
    bool Cancelled,
    bool ScanComplete,
    Guid? AfterPhotoId,
    int MissingPhotos,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc)
{
    public static CoffeeCutoutBackfillRunDto FromEntity(CoffeeCutoutBackfillRun run) => new(
        run.Id,
        run.RecipeVersion,
        run.BatchSize,
        run.Paused,
        run.Cancelled,
        run.ScanComplete,
        run.AfterPhotoId,
        run.MissingPhotos,
        run.CreatedAtUtc,
        run.UpdatedAtUtc);
}
