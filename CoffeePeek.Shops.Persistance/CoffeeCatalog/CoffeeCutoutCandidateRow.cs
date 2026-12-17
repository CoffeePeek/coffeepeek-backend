namespace CoffeePeek.Shops.Persistance.CoffeeCatalog;

internal sealed class CoffeeCutoutCandidateRow
{
    public Guid MediaPhotoId { get; set; }
    public string SourceKey { get; set; } = null!;
    public Guid[] ProductIds { get; set; } = [];
}
