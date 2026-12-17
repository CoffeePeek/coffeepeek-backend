using CoffeePeek.Contract.Dtos.EditorialCollections;
using CoffeePeek.Contract.Events;
using CoffeePeek.Shops.Application.Features.EditorialCollections;
using CoffeePeek.Shops.Domain.Aggregates.EditorialCollectionAggregate;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.EditorialCollections;

public sealed partial class EditorialCollectionsStore
{
    public Task<EditorialCollectionAdminDto> CreateAsync(Guid actor, CreateEditorialCollectionRequest request, CancellationToken ct) =>
        ExecuteAsync(actor, request.RequestId, "create", null, request, async () => {
            var id = Guid.NewGuid();
            var row = EditorialCollection.Create(id, actor);
            db.EditorialCollections.Add(row);
            // Persist identity before its document to avoid circular pointer FK insertion.
            await FlushAsync(ct);
            await SaveDocumentAsync(actor, row, request.Draft, null, ct);
            db.EditorialCollectionAudits.Add(new(id, actor, "Created", row.Revision, null, row.DraftRevisionId));
            return row;
        }, ct);

    public Task<EditorialCollectionAdminDto> SaveAsync(Guid actor, Guid id, SaveEditorialCollectionRequest request, CancellationToken ct) =>
        ExecuteAsync(actor, request.RequestId, "save", id, request, async () => {
            var row = await RequiredAsync(id, ct);
            EnsureRevision(row, request.ExpectedRevision);
            var previous = await RevisionAsync(row.DraftRevisionId!.Value, ct);
            await SaveDocumentAsync(actor, row, request.Draft, previous, ct);
            db.EditorialCollectionAudits.Add(new(id, actor, "Saved", row.Revision, previous.Id, row.DraftRevisionId));
            return row;
        }, ct);

    public Task<EditorialCollectionAdminDto> PublishAsync(Guid actor, Guid id, PublishEditorialCollectionRequest request, CancellationToken ct) =>
        ExecuteAsync(actor, request.RequestId, "publish", id, request, async () => {
            var row = await RequiredAsync(id, ct);
            EnsureRevision(row, request.ExpectedRevision);
            if (request.RevisionId != row.DraftRevisionId)
                throw new EditorialCollectionException("Publish the current saved revision.", 409, "REVISION_CONFLICT", row.Revision);
            var draft = await db.EditorialCollectionRevisions.Include(r => r.Items).SingleAsync(r => r.Id == request.RevisionId, ct);
            await ValidatePublicationAsync(draft, ct);
            var old = row.PublishedRevisionId;
            row.Publish(draft.Id, actor);
            db.EditorialCollectionAudits.Add(new(id, actor, "Published", row.Revision, old, draft.Id));
            return row;
        }, ct);

    public Task<EditorialCollectionAdminDto> HideAsync(Guid actor, Guid id, EditorialCollectionTransitionRequest request, CancellationToken ct) =>
        TransitionAsync(actor, id, request, false, ct);

    public Task<EditorialCollectionAdminDto> ShowAsync(Guid actor, Guid id, EditorialCollectionTransitionRequest request, CancellationToken ct) =>
        TransitionAsync(actor, id, request, true, ct);

    private Task<EditorialCollectionAdminDto> TransitionAsync(Guid actor, Guid id, EditorialCollectionTransitionRequest request, bool show, CancellationToken ct) =>
        ExecuteAsync(actor, request.RequestId, show ? "show" : "hide", id, request, async () => {
            var row = await RequiredAsync(id, ct);
            EnsureRevision(row, request.ExpectedRevision);
            if (show) row.Show(actor); else row.Hide(actor);
            db.EditorialCollectionAudits.Add(new(id, actor, show ? "Shown" : "Hidden", row.Revision,
                row.PublishedRevisionId, row.PublishedRevisionId));
            return row;
        }, ct);

    private async Task SaveDocumentAsync(Guid actor, EditorialCollection row, EditorialCollectionDraftInput input,
        EditorialCollectionRevision? previous, CancellationToken ct)
    {
        if (input == null || input.Items == null || input.Items.Length > 50 || input.Items.Any(i => i == null)
            || (input.RemoveCover && input.CoverUpload != null))
            throw new EditorialCollectionException("Invalid draft content.", 400, "INVALID_COLLECTION");
        await ValidateReferencesAsync(input, previous, ct);
        var photo = input.RemoveCover ? null : previous?.CoverPhotoId is { } oldPhoto
            ? new EditorialCollectionCover(oldPhoto, previous.CoverStorageKey!, previous.CoverContentType!, previous.CoverSizeBytes ?? 0) : null;
        if (input.CoverUpload is { } upload)
        {
            if (string.IsNullOrWhiteSpace(upload.StorageKey) || upload.StorageKey.Length > 255)
                throw new EditorialCollectionException("Invalid cover upload.", 400, "INVALID_COVER");
            photo = await covers.ClaimAsync(actor, row.Id, upload.StorageKey, ct);
            if (upload.PhotoId.HasValue && upload.PhotoId.Value != photo.PhotoId)
                throw new EditorialCollectionException("Cover upload does not match the reserved photo.", 400, "INVALID_COVER");
        }
        var document = EditorialCollectionRevision.Create(row.Id, (previous?.Number ?? 0) + 1, actor,
            input.TitleRu, input.TitleBe, input.DescriptionRu, input.DescriptionBe, input.Scope, input.CityId, input.SortOrder,
            photo?.PhotoId, photo?.StorageKey, photo?.ContentType, photo?.SizeBytes,
            input.Items.Select(i => (i.ShopId, i.NoteRu, i.NoteBe)));
        db.EditorialCollectionRevisions.Add(document);
        // Insert immutable revision first; changing root pointer follows inside same transaction.
        await FlushAsync(ct);
        row.SaveDraft(document, actor);
        if (photo != null && input.CoverUpload != null)
            await bus.PublishAsync(new EditorialCollectionCoverAttachedEvent(row.Id, photo.PhotoId));
    }

    private async Task ValidateReferencesAsync(EditorialCollectionDraftInput input, EditorialCollectionRevision? previous, CancellationToken ct)
    {
        if (input.Scope == "City" && !await db.Cities.AnyAsync(c => c.Id == input.CityId, ct))
            throw new EditorialCollectionException("Select an existing city.", 400, "INVALID_CITY");
        var old = previous?.Items.Select(i => i.ShopId).ToHashSet() ?? [];
        var added = input.Items.Where(i => !old.Contains(i.ShopId)).Select(i => i.ShopId).Distinct().ToArray();
        var eligible = await AvailableShops().Where(s => added.Contains(s.Id))
            .Select(s => new { s.Id, CityId = s.Location == null ? (Guid?)null : s.Location.CityId }).ToArrayAsync(ct);
        if (eligible.Length != added.Length || (input.Scope == "City" && eligible.Any(s => s.CityId != input.CityId)))
            throw new EditorialCollectionException("Only public coffee shops matching the collection city can be added.", 400, "INVALID_SHOPS");
    }

    private async Task ValidatePublicationAsync(EditorialCollectionRevision draft, CancellationToken ct)
    {
        var selected = draft.Items.Select(i => i.ShopId).ToArray();
        var shops = await AvailableShops().Where(s => selected.Contains(s.Id))
            .Select(s => new { s.Id, CityId = s.Location == null ? (Guid?)null : s.Location.CityId }).ToArrayAsync(ct);
        if (draft.CoverPhotoId == null || shops.Length == 0)
            throw new EditorialCollectionException("A ready cover and at least one available coffee shop are required.", 400, "PUBLICATION_INVALID");
        if (draft.Scope == "City" && (!await db.Cities.AnyAsync(c => c.Id == draft.CityId, ct)
            || shops.Any(s => s.CityId != draft.CityId)))
            throw new EditorialCollectionException("Every available coffee shop must match the collection city.", 400, "PUBLICATION_INVALID");
    }

    private async Task FlushAsync(CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        { throw new EditorialCollectionException("Collection changed; reload before saving.", 409, "REVISION_CONFLICT"); }
    }
}
