using CoffeePeek.MediaService.Configuration;
using CoffeePeek.MediaService.Data;
using CoffeePeek.MediaService.Repositories;
using CoffeePeek.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.MediaService.Services;

/// <summary>Bounded cleanup of private cover uploads abandoned for at least 24 hours.</summary>
public sealed class CollectionCoverCleanup(MediaDbContext db, IPhotoRepository repository, IStorageService storage,
    ICollectionCoverReferenceLookup references, TimeProvider clock, IUnitOfWork unitOfWork,
    ILogger<CollectionCoverCleanup> logger)
{
    public async Task RunAsync(CancellationToken ct)
    {
        var cutoff = clock.GetUtcNow().UtcDateTime.AddHours(-24);
        // Claiming can happen near the upload's expiry. Give the Shops transaction its own
        // grace period before treating an uncommitted reference as an abandoned save.
        var candidates = await db.Photos.AsNoTracking().Where(p => (p.Status == PhotoStatus.Pending || p.Status == PhotoStatus.Deleted)
                && (p.ClaimedAtUtc ?? p.UploadedAt) < cutoff
                && p.BucketType == BucketType.CheckIn && p.StorageKey.StartsWith("collection-covers/"))
            .OrderBy(p => p.UploadedAt).Take(100).Select(p => new { p.Id, p.OwnerId, Key = p.OriginalStorageKey ?? p.StorageKey }).ToArrayAsync(ct);
        await CleanupBatch.RunAsync(candidates, c => c.Id, c => CleanAsync(c.Id, c.OwnerId, c.Key, cutoff, ct), db, logger, ct);
    }

    private async Task CleanAsync(Guid id, Guid ownerId, string key, DateTime cutoff, CancellationToken ct)
    {
        await using var claimLock = await repository.AcquireClaimLocksAsync(ownerId, [key], ct);
        var photo = (await repository.GetClaimPhotosAsync(ownerId, [key], ct)).SingleOrDefault(p => p.Id == id);
        if (photo == null || photo.Status is not (PhotoStatus.Pending or PhotoStatus.Deleted)
            || (photo.ClaimedAtUtc ?? photo.UploadedAt) >= cutoff) return;
        bool? current = photo.Status == PhotoStatus.Pending && photo.CollectionId is { } collectionId && photo.CollectionCoverValidatedAtUtc != null
            ? await references.IsCurrentAsync(photo.OwnerId, collectionId, photo.Id, ct) : false;
        if (current == null) return;
        if (current == true) await ConfirmAsync(photo, ct);
        else await DeleteAsync(photo, ct);
    }

    private async Task ConfirmAsync(PhotoMetadata photo, CancellationToken ct)
    {
        await storage.MarkAsPermanent(photo.StorageKey, BucketType.CheckIn, ct);
        photo.Status = PhotoStatus.Confirmed;
        await unitOfWork.SaveChangesAsync(ct);
    }

    private async Task DeleteAsync(PhotoMetadata photo, CancellationToken ct)
    {
        await storage.Delete(photo.StorageKey, BucketType.CheckIn, ct);
        if (photo.OriginalStorageKey is { } original && original != photo.StorageKey)
            await storage.Delete(original, BucketType.CheckIn, ct);
        // Sealing may have copied the object before its new key could be saved in metadata.
        var sealedKey = CollectionCoverPhotoStorageKey.Sealed(photo.Id, photo.OriginalStorageKey ?? photo.StorageKey);
        if (sealedKey != photo.StorageKey && sealedKey != photo.OriginalStorageKey)
            await storage.Delete(sealedKey, BucketType.CheckIn, ct);
        db.Photos.Remove(photo);
        await unitOfWork.SaveChangesAsync(ct);
    }
}
