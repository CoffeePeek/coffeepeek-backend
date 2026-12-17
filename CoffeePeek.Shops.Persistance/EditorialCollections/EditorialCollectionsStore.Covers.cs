using CoffeePeek.Shops.Application.Features.EditorialCollections;
using Microsoft.EntityFrameworkCore;
namespace CoffeePeek.Shops.Persistance.EditorialCollections;

public sealed partial class EditorialCollectionsStore
{
    public async Task<EditorialCollectionCoverAccess?> AdminCoverAsync(Guid id, Guid photoId, string variant, CancellationToken ct)
    {
        if (variant is not ("source" or "card" or "thumbnail"))
            throw new EditorialCollectionException("Invalid cover variant.", 400, "INVALID_COVER");
        var revision = await db.EditorialCollectionRevisions.AsNoTracking().Where(r => r.CollectionId == id && r.CoverPhotoId == photoId)
            .OrderByDescending(r => r.Number).FirstOrDefaultAsync(ct);
        return revision?.CoverStorageKey is { } key && revision.CoverContentType is { } type ? new(id, photoId, key, type, variant) : null;
    }

    public async Task<EditorialCollectionCoverAccess?> PublicCoverAsync(string slug, Guid photoId, string variant, CancellationToken ct)
    {
        if (variant is not ("card" or "thumbnail"))
            throw new EditorialCollectionException("Invalid public cover variant.", 400, "INVALID_COVER");
        var root = await PublicRootAsync(slug, ct);
        if (root == null) return null;
        var revision = await db.EditorialCollectionRevisions.AsNoTracking()
            .SingleOrDefaultAsync(r => r.CollectionId == root.Id && r.Id == root.PublishedRevisionId && r.CoverPhotoId == photoId, ct);
        return revision?.CoverStorageKey is { } key && revision.CoverContentType is { } type ? new(root.Id, photoId, key, type, variant) : null;
    }

    public Task<bool> IsCoverReferencedAsync(Guid collectionId, Guid photoId, CancellationToken ct) =>
        db.EditorialCollectionRevisions.AsNoTracking().AnyAsync(r => r.CollectionId == collectionId && r.CoverPhotoId == photoId, ct);
}
