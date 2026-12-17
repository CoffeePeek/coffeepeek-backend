namespace CoffeePeek.Shops.Persistance.CoffeeCatalog;

internal sealed class RoasterShelfQueryRow
{
    public int Total { get; set; }
    public string ShelfVersion { get; set; } = null!;
    public DateTime? UpdatedAtUtc { get; set; }
    public Guid? Id { get; set; }
    public string? Slug { get; set; }
    public string? Name { get; set; }
    public string? Subtitle { get; set; }
    public string? StorageKey { get; set; }
    public string? CutoutKey { get; set; }
    public int? CutoutWidth { get; set; }
    public int? CutoutHeight { get; set; }
    public DateTime? CutoutUpdatedAtUtc { get; set; }
    public decimal? Price { get; set; }
    public string? Currency { get; set; }
    public int? WeightGrams { get; set; }
}
