namespace CoffeePeek.Contract.Dtos.EditorialCollections;

public sealed class EditorialCollectionAdminDto
{
    public Guid Id { get; init; }
    public string Slug { get; init; } = "";
    public string Status { get; init; } = "Draft";
    public long Revision { get; init; }
    public Guid DraftRevisionId { get; init; }
    public Guid? PublishedRevisionId { get; init; }
    public bool HasUnpublishedChanges { get; init; }
    public DateTime CreatedAtUtc { get; init; }
    public DateTime UpdatedAtUtc { get; init; }
    public Guid UpdatedBy { get; init; }
    public EditorialCollectionRevisionDto Draft { get; init; } = new();
    public EditorialCollectionRevisionDto? Published { get; init; }
}
