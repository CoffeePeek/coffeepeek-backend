using System.Net;
using CoffeePeek.Contract.Dtos.EditorialCollections;
using CoffeePeek.MediaService.Configuration;
using CoffeePeek.MediaService.Data;
using CoffeePeek.MediaService.Repositories;
using CoffeePeek.MediaService.Services;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Response;

namespace CoffeePeek.MediaService.Handlers;

public sealed class ClaimEditorialCollectionCoverHandler(IPhotoRepository photos, EditorialCoverObjects objects,
    IUnitOfWork unitOfWork)
{
    public async Task<Response<ClaimedEditorialCollectionCoverDto>> ClaimAsync(ClaimEditorialCollectionCoverRequest request,
        Guid actorId, CancellationToken ct)
    {
        if (actorId == Guid.Empty || request.CollectionId == Guid.Empty || string.IsNullOrWhiteSpace(request.StorageKey)
            || request.StorageKey.Length > 255 || !request.StorageKey.StartsWith(EditorialCoverStorageKey.Prefix, StringComparison.Ordinal))
            return Invalid();
        await using var claimLock = await photos.AcquireClaimLocksAsync(request.CollectionId, [request.StorageKey], ct);
        var matches = await photos.GetClaimPhotosAsync(request.CollectionId, [request.StorageKey], ct);
        var photo = matches is [var match] ? match : null;
        if (!IsOwnedReservation(photo, request.CollectionId, actorId)) return Invalid();
        if (photo!.Status is not (PhotoStatus.Pending or PhotoStatus.Confirmed)
            || photo.CollectionCoverValidatedAtUtc == null && photo.IsExpired) return Invalid();
        photo.ClaimedAtUtc = DateTime.UtcNow;
        await unitOfWork.SaveChangesAsync(ct);
        if (photo.CollectionCoverValidatedAtUtc != null) return Success(photo);
        if (!await objects.PrepareAsync(photo, ct))
        {
            await objects.DeleteAsync(photo, ct);
            photo.Status = PhotoStatus.Deleted;
            photo.DeletedAt = DateTime.UtcNow;
            await unitOfWork.SaveChangesAsync(ct);
            return Invalid();
        }
        await unitOfWork.SaveChangesAsync(ct);
        return Success(photo);
    }

    private static bool IsOwnedReservation(PhotoMetadata? photo, Guid collectionId, Guid actorId) => photo != null
        && photo.OwnerType == OwnerType.EditorialCollection && photo.OwnerId == collectionId && photo.CollectionId == collectionId
        && photo.EditorialUploadedById == actorId && photo.BucketType == BucketType.CheckIn
        && photo.CheckInId == null && photo.ShelfBagId == null && photo.ShopAttachmentId == null && photo.OwnershipClaimId == null
        && (photo.OriginalStorageKey ?? photo.StorageKey).StartsWith(EditorialCoverStorageKey.Prefix, StringComparison.Ordinal);

    private static Response<ClaimedEditorialCollectionCoverDto> Success(PhotoMetadata photo) =>
        Response<ClaimedEditorialCollectionCoverDto>.Success(new(photo.Id, photo.StorageKey, photo.ContentType, photo.SizeBytes));

    private static Response<ClaimedEditorialCollectionCoverDto> Invalid() =>
        Response<ClaimedEditorialCollectionCoverDto>.Error(HttpStatusCode.BadRequest,
            "Cover must be this moderator's unused editorial upload for this collection, with a valid 3:2 crop and a source up to 1280 px.");
}
