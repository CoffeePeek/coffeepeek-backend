namespace CoffeePeek.Contract.Dtos.EditorialCollections;

public sealed class SaveEditorialCollectionRequest
{
    public Guid RequestId { get; init; }
    public long ExpectedRevision { get; init; }
    public EditorialCollectionDraftInput Draft { get; init; } = new();
}
