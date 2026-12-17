namespace CoffeePeek.Contract.Dtos.EditorialCollections;

public sealed class EditorialCollectionHistoryDto
{
    public Guid Id { get; init; }
    public string Action { get; init; } = "";
    public Guid ActorId { get; init; }
    public string? ActorName { get; init; }
    public DateTime CreatedAtUtc { get; init; }
    public long Revision { get; init; }
    public Guid? FromRevisionId { get; init; }
    public Guid? ToRevisionId { get; init; }
}
