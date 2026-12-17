using CoffeePeek.Contract.Events;
using CoffeePeek.MediaService.Configuration;
using CoffeePeek.MediaService.Data;
using CoffeePeek.MediaService.Repositories;
using CoffeePeek.MediaService.Services;
using CoffeePeek.Shared.Kernel;

namespace CoffeePeek.MediaService.Consumers;

public sealed class EditorialCollectionCoverAttachedHandler(IPhotoRepository photos, EditorialCoverObjects objects,
    IUnitOfWork unitOfWork)
{
    public async Task Handle(EditorialCollectionCoverAttachedEvent message, CancellationToken ct)
    {
        var photo = await photos.GetByIdAsync(message.PhotoId, ct);
        if (photo == null || photo.OwnerType != OwnerType.EditorialCollection || photo.OwnerId != message.CollectionId) return;
        var original = photo.OriginalStorageKey ?? photo.StorageKey;
        await using var claimLock = await photos.AcquireClaimLocksAsync(message.CollectionId, [original], ct);
        photo = (await photos.GetClaimPhotosAsync(message.CollectionId, [original], ct)).SingleOrDefault(p => p.Id == message.PhotoId);
        if (photo == null || photo.OwnerType != OwnerType.EditorialCollection || photo.OwnerId != message.CollectionId
            || photo.CollectionId != message.CollectionId || photo.BucketType != BucketType.CheckIn
            || photo.Status != PhotoStatus.Pending || photo.CollectionCoverValidatedAtUtc == null
            || photo.StorageKey != EditorialCoverStorageKey.Card(photo.Id)) return;
        await objects.ConfirmAsync(photo, ct);
        await unitOfWork.SaveChangesAsync(ct);
    }
}
