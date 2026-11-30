namespace CoffeePeek.Contract.Dtos.EditorialCollections;

public sealed class EditorialCollectionAdminSummary
{
    public Guid Id { get; init; }
    public string Slug { get; init; } = "";
    public string Status { get; init; } = "Draft";
    public long Revision { get; init; }
    public Guid DraftRevisionId { get; init; }
    public Guid? PublishedRevisionId { get; init; }
    public bool HasUnpublishedChanges { get; init; }
    public DateTime CreatedAtUtc { get; init; }
    public DateTime UpdatedAtUtc { get; init; }
    public Guid UpdatedBy { get; init; }
    public string TitleRu { get; init; } = "";
    public string? TitleBe { get; init; }
    public string Scope { get; init; } = "Global";
    public Guid? CityId { get; init; }
    public string? CityName { get; init; }
    public int SortOrder { get; init; }
    public EditorialCollectionCoverDto? Cover { get; init; }
    public int VisibleShopCount { get; init; }
    public int TotalShopCount { get; init; }
}
