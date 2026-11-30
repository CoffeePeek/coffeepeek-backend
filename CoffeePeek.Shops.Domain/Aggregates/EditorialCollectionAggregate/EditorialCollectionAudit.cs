namespace CoffeePeek.Shops.Domain.Aggregates.EditorialCollectionAggregate;
public sealed class EditorialCollectionAudit
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid CollectionId { get; private set; }
    public Guid ActorId { get; private set; }
    public string Action { get; private set; } = "";
    public DateTime CreatedAtUtc { get; private set; } = DateTime.UtcNow;
    public long Revision { get; private set; }
    public Guid? FromRevisionId { get; private set; }
    public Guid? ToRevisionId { get; private set; }
    private EditorialCollectionAudit() { }
    public EditorialCollectionAudit(Guid collectionId, Guid actorId, string action, long revision, Guid? from, Guid? to)
    { CollectionId = collectionId; ActorId = actorId; Action = action; Revision = revision; FromRevisionId = from; ToRevisionId = to; }
}
