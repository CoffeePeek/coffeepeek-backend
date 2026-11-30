namespace CoffeePeek.Contract.Dtos.EditorialCollections;

public sealed class EditorialCollectionShopOptionsPage
{
    public EditorialCollectionShopOption[] Items { get; init; } = [];
    public string? NextCursor { get; init; }
}
