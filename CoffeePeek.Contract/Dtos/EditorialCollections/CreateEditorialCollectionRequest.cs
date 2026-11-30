namespace CoffeePeek.Contract.Dtos.EditorialCollections;

public sealed class CreateEditorialCollectionRequest
{
    public Guid RequestId { get; init; }
    public EditorialCollectionDraftInput Draft { get; init; } = new();
}
