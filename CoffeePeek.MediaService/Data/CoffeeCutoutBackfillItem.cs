namespace CoffeePeek.MediaService.Data;

public sealed class CoffeeCutoutBackfillItem
{
    public Guid RunId { get; set; }
    public Guid PhotoId { get; set; }
    public Guid JobId { get; set; }
    public Guid[] ProductIds { get; set; } = [];
}
