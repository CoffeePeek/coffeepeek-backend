namespace CoffeePeek.Contract.Dtos.EditorialCollections;

public sealed class EditorialCollectionTransitionRequest
{
    public Guid RequestId { get; init; }
    public long ExpectedRevision { get; init; }
}
