namespace CoffeePeek.Contract.Dtos.EditorialCollections;

public sealed class EditorialCollectionPublicDetail
{
    public Guid Id { get; init; }
    public string Slug { get; init; } = "";
    public string CanonicalPath { get; init; } = "";
    public string Title { get; init; } = "";
    public string? Description { get; init; }
    public string Scope { get; init; } = "Global";
    public Guid? CityId { get; init; }
    public string? CityName { get; init; }
    public int SortOrder { get; init; }
    public EditorialCollectionCoverDto? Cover { get; init; }
    public int VisibleShopCount { get; init; }
    public Guid PublishedRevisionId { get; init; }
    public DateTime? PublishedAtUtc { get; init; }
    public EditorialCollectionPublicItem[] Items { get; init; } = [];
    public string? NextCursor { get; init; }
}
