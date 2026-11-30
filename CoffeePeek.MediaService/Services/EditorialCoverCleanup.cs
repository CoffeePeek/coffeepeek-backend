using CoffeePeek.MediaService.Configuration;
using CoffeePeek.MediaService.Data;
using CoffeePeek.MediaService.Repositories;
using CoffeePeek.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.MediaService.Services;

public sealed class EditorialCoverCleanup(MediaDbContext db, IPhotoRepository photos, EditorialCoverObjects objects,
    IEditorialCoverReferenceLookup references, TimeProvider clock, IUnitOfWork unitOfWork)
{
    public async Task RunAsync(CancellationToken ct)
    {
        var cutoff = clock.GetUtcNow().UtcDateTime.AddHours(-24);
        var candidates = await db.Photos.AsNoTracking().Where(p => p.OwnerType == OwnerType.EditorialCollection
            && (p.Status == PhotoStatus.Pending || p.Status == PhotoStatus.Deleted) && p.BucketType == BucketType.CheckIn
            && (p.ClaimedAtUtc ?? p.UploadedAt) < cutoff && p.StorageKey.StartsWith(EditorialCoverStorageKey.Prefix))
            .OrderBy(p => p.UploadedAt).Take(100).Select(p => new { p.Id, p.OwnerId, Key = p.OriginalStorageKey ?? p.StorageKey }).ToArrayAsync(ct);
        foreach (var candidate in candidates)
        {
            await using var claimLock = await photos.AcquireClaimLocksAsync(candidate.OwnerId, [candidate.Key], ct);
            var photo = (await photos.GetClaimPhotosAsync(candidate.OwnerId, [candidate.Key], ct)).SingleOrDefault(p => p.Id == candidate.Id);
            if (photo == null || photo.OwnerType != OwnerType.EditorialCollection
                || photo.Status is not (PhotoStatus.Pending or PhotoStatus.Deleted) || (photo.ClaimedAtUtc ?? photo.UploadedAt) >= cutoff) continue;
            var referenced = photo.Status == PhotoStatus.Pending && photo.CollectionCoverValidatedAtUtc != null
                ? await references.IsReferencedAsync(photo.OwnerId, photo.Id, ct) : false;
            if (referenced == null) continue;
            if (referenced == true) await objects.ConfirmAsync(photo, ct);
            else
            {
                await objects.DeleteAsync(photo, ct);
                db.Photos.Remove(photo);
            }
            await unitOfWork.SaveChangesAsync(ct);
        }
    }
}
