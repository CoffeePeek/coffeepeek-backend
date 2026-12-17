using CoffeePeek.Contract.Events;
using CoffeePeek.MediaService.Data;
using CoffeePeek.MediaService.Configuration;
using CoffeePeek.MediaService.Events;
using CoffeePeek.MediaService.Repositories;
using Wolverine;
using Wolverine.EntityFrameworkCore.Internals;

namespace CoffeePeek.MediaService.Consumers;

public class PhotoReplacedHandler(IPhotoRepository photoRepository)
{
    public async Task<object?> Handle(PhotoReplacedEvent message, CancellationToken ct)
    {
        // Older Account envelopes carry Account-local IDs and cannot safely retire avatars.
        if (message.OwnerType == "User") return null;

        var oldPhoto = await photoRepository.GetByIdAsync(message.OldPhotoId, ct);
        if (oldPhoto is null || oldPhoto.OwnerType == OwnerType.EditorialCollection || oldPhoto.Id == message.NewPhotoId
            || oldPhoto.Status is PhotoStatus.PendingDeletion or PhotoStatus.Deleted) return null;

        oldPhoto.Status = PhotoStatus.PendingDeletion;

        return new OutgoingMessage(
            new Envelope(new DeletePhotoFromStorageEvent(message.OldPhotoId, oldPhoto.StorageKey))
            {
                DeliverWithin = TimeSpan.FromHours(1)
            });
    }

    public Task<object?> Handle(AvatarReplacedEvent message, CancellationToken ct) => ReplaceAvatarAsync(message, ct);

    private async Task<object?> ReplaceAvatarAsync(AvatarReplacedEvent message, CancellationToken ct)
    {
        if (message.OwnerId == Guid.Empty || string.IsNullOrWhiteSpace(message.OldStorageKey)) return null;
        var mediaId = message.OldMediaPhotoId;
        if (mediaId == null)
        {
            // Legacy Account rows have no Media ID. Accept only an unambiguous current key.
            var candidates = await photoRepository.GetByStorageKeysAsync(message.OwnerId, [message.OldStorageKey], ct);
            if (candidates.Where(photo => MatchesAvatar(photo, message)).Take(2).ToArray() is not [var legacy]) return null;
            mediaId = legacy.Id;
        }

        await photoRepository.LockPhotoForTransactionAsync(mediaId.Value, ct);
        var matches = await photoRepository.GetClaimPhotosAsync(message.OwnerId, [message.OldStorageKey], ct);
        var oldPhoto = matches.SingleOrDefault(photo => photo.Id == mediaId && MatchesAvatar(photo, message));
        if (oldPhoto is null || oldPhoto.Id == message.NewMediaPhotoId
            || oldPhoto.Status is PhotoStatus.PendingDeletion or PhotoStatus.Deleted) return null;

        oldPhoto.Status = PhotoStatus.PendingDeletion;
        return new DeletePhotoFromStorageEvent(oldPhoto.Id, oldPhoto.StorageKey);
    }

    private static bool MatchesAvatar(PhotoMetadata photo, AvatarReplacedEvent message) =>
        photo.OwnerId == message.OwnerId && photo.OwnerType == OwnerType.User && photo.BucketType == BucketType.User
        && photo.StorageKey == message.OldStorageKey;
}
