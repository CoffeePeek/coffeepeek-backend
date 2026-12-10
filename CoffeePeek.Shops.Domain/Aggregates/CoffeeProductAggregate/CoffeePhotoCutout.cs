namespace CoffeePeek.Shops.Domain.Aggregates.CoffeeProductAggregate;

/// <summary>Media result retained independently of product bindings, including results arriving before import.</summary>
public sealed class CoffeePhotoCutout
{
    public Guid MediaPhotoId { get; private set; }
    public int RecipeVersion { get; private set; }
    public Guid JobId { get; private set; }
    public string SourceKey { get; private set; } = null!;
    public string Status { get; private set; } = null!;
    public string? StorageKey { get; private set; }
    public int? Width { get; private set; }
    public int? Height { get; private set; }
    public double? QualityScore { get; private set; }
    public string? FailureCode { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
}
