namespace CoffeePeek.Contract.Dtos.EditorialCollections;

public sealed class EditorialCollectionItemInput
{
    public Guid ShopId { get; init; }
    public string? NoteRu { get; init; }
    public string? NoteBe { get; init; }
}
