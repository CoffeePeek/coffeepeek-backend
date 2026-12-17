namespace CoffeePeek.Contract.Dtos.EditorialCollections;

public sealed class EditorialCollectionPage
{
    public EditorialCollectionSummary[] Items { get; init; } = [];
    public string? NextCursor { get; init; }
}
