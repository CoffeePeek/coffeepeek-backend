namespace CoffeePeek.Contract.Dtos.EditorialCollections;

public sealed class EditorialCollectionPublicItemsPage
{
    public EditorialCollectionPublicItem[] Items { get; init; } = [];
    public string? NextCursor { get; init; }
}
