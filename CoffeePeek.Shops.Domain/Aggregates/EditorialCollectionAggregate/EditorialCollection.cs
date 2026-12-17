using CoffeePeek.Shared.Kernel.Exceptions;
namespace CoffeePeek.Shops.Domain.Aggregates.EditorialCollectionAggregate;

/// <summary>Service-owned editorial identity. Staff IDs are audit metadata, never ownership.</summary>
public sealed class EditorialCollection
{
    public Guid Id { get; private set; }
    public string Slug { get; private set; } = "";
    public string Status { get; private set; } = "Draft";
    public long Revision { get; private set; }
    public Guid? DraftRevisionId { get; private set; }
    public Guid? PublishedRevisionId { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public DateTime? PublishedAtUtc { get; private set; }
    public Guid UpdatedBy { get; private set; }
    private readonly List<EditorialCollectionRevision> _revisions = [];
    public IReadOnlyCollection<EditorialCollectionRevision> Revisions => _revisions.AsReadOnly();
    private EditorialCollection() { }
    public static EditorialCollection Create(Guid id, Guid actor) => new()
    {
        Id = id, Slug = "coffeepeek-" + id.ToString("N"), CreatedAtUtc = DateTime.UtcNow,
        UpdatedAtUtc = DateTime.UtcNow, UpdatedBy = actor
    };
    public void SaveDraft(EditorialCollectionRevision revision, Guid actor)
    {
        if (revision.CollectionId != Id) throw new DomainException("Revision belongs to another collection.");
        if (!_revisions.Any(r => r.Id == revision.Id)) _revisions.Add(revision);
        DraftRevisionId = revision.Id; Touch(actor);
    }
    public void Publish(Guid revisionId, Guid actor)
    {
        if (DraftRevisionId != revisionId) throw new DomainException("Only the current saved draft can be published.");
        var draft = Revisions.Single(r => r.Id == revisionId);
        if (draft.CoverPhotoId == null || draft.Items.Count == 0) throw new DomainException("Cover and at least one shop are required.");
        PublishedRevisionId = revisionId; Status = "Published"; PublishedAtUtc = DateTime.UtcNow; Touch(actor);
    }
    public void Hide(Guid actor)
    {
        if (PublishedRevisionId == null) throw new DomainException("An unpublished collection cannot be hidden.");
        Status = "Hidden"; Touch(actor);
    }
    public void Show(Guid actor)
    {
        if (PublishedRevisionId == null) throw new DomainException("Publish a revision before showing the collection.");
        Status = "Published"; Touch(actor);
    }
    private void Touch(Guid actor) { Revision++; UpdatedAtUtc = DateTime.UtcNow; UpdatedBy = actor; }
}
