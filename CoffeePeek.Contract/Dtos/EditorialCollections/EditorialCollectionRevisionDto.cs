namespace CoffeePeek.Contract.Dtos.EditorialCollections;

public sealed class EditorialCollectionRevisionDto
{
    public Guid Id { get; init; }
    public long Number { get; init; }
    public string TitleRu { get; init; } = "";
    public string? TitleBe { get; init; }
    public string? DescriptionRu { get; init; }
    public string? DescriptionBe { get; init; }
    public string Scope { get; init; } = "Global";
    public Guid? CityId { get; init; }
    public string? CityName { get; init; }
    public int SortOrder { get; init; }
    public EditorialCollectionCoverDto? Cover { get; init; }
    public EditorialCollectionItemDto[] Items { get; init; } = [];
    public int VisibleShopCount { get; init; }
    public int TotalShopCount { get; init; }
    public DateTime CreatedAtUtc { get; init; }
}
