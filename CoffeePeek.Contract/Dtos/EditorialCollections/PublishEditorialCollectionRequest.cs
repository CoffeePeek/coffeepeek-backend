namespace CoffeePeek.Contract.Dtos.EditorialCollections;

public sealed class PublishEditorialCollectionRequest
{
    public Guid RequestId { get; init; }
    public long ExpectedRevision { get; init; }
    public Guid RevisionId { get; init; }
}
