namespace CoffeePeek.Shops.Domain.Aggregates.EditorialCollectionAggregate;
/// <summary>Durable command receipt; staff identity is audit/idempotency metadata without a user FK.</summary>
public sealed class EditorialCollectionOperation
{
    public Guid ActorId { get; private set; }
    public Guid RequestId { get; private set; }
    public Guid CollectionId { get; private set; }
    public string Fingerprint { get; private set; } = "";
    public string ResponseJson { get; private set; } = "";
    public DateTime CreatedAtUtc { get; private set; } = DateTime.UtcNow;
    private EditorialCollectionOperation() { }
    public EditorialCollectionOperation(Guid actorId, Guid requestId, Guid collectionId, string fingerprint, string responseJson)
    { ActorId = actorId; RequestId = requestId; CollectionId = collectionId; Fingerprint = fingerprint; ResponseJson = responseJson; }
}
