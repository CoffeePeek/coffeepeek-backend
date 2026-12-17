namespace CoffeePeek.MediaService.Data;

public sealed class CoffeeCutoutBackfillRun
{
    public Guid Id { get; set; }
    public int RecipeVersion { get; set; }
    public int BatchSize { get; set; }
    public bool Paused { get; set; } = true;
    public bool Cancelled { get; set; }
    public bool ScanComplete { get; set; }
    public Guid? AfterPhotoId { get; set; }
    public int MissingPhotos { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
