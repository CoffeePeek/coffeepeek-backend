namespace CoffeePeek.MediaService.Data;

public sealed class CoffeeCutoutJob
{
    public Guid Id { get; set; }
    public Guid PhotoId { get; set; }
    public string SourceKey { get; set; } = null!;
    public int RecipeVersion { get; set; }
    public string Status { get; set; } = "Pending";
    public int Priority { get; set; }
    public int Attempts { get; set; }
    public Guid? LeaseToken { get; set; }
    public DateTime? LeaseUntilUtc { get; set; }
    public DateTime NextAttemptAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public string? StorageKey { get; set; }
    public int? Width { get; set; }
    public int? Height { get; set; }
    public double? QualityScore { get; set; }
    public string? FailureCode { get; set; }
}
