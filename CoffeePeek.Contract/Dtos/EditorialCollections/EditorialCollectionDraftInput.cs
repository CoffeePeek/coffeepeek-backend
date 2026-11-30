namespace CoffeePeek.Contract.Dtos.EditorialCollections;

public sealed class EditorialCollectionDraftInput
{
    public string TitleRu { get; init; } = "";
    public string? TitleBe { get; init; }
    public string? DescriptionRu { get; init; }
    public string? DescriptionBe { get; init; }
    public string Scope { get; init; } = "Global";
    public Guid? CityId { get; init; }
    public int SortOrder { get; init; } = 100;
    public EditorialCollectionItemInput[] Items { get; init; } = [];
    public EditorialCoverUpload? CoverUpload { get; init; }
    public bool RemoveCover { get; init; }
}
