using CoffeePeek.Account.Domain.Entities;
using CoffeePeek.Account.Domain.Entities.PhotoMetadataAggregate;
using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Contract.Events;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Response;
using Wolverine.Attributes;

namespace CoffeePeek.Account.Application.Features.User.UpdateUserProfile.UpdateAvatar;

public static class UpdateUserAvatarRequestHandler
{
    [Transactional]
    public static async Task<(UpdateEntityResponse<PhotoMetadata>, AvatarReplacedEvent?)> Handle(
        UpdateUserAvatarCommand request, 
        IUserRepository userRepository,
        IPhotoMetadataRepository photoMetadataRepository,
        IAvatarUploadConfirmation media,
        CancellationToken ct)
    {
        var user = await userRepository.GetById(request.UserId, ct)
                   ?? throw new NotFoundException($"User with ID {request.UserId} not found");
        if (user.IsSoftDelete || user.IsBlocked)
            throw new NotFoundException($"User with ID {request.UserId} not found");

        var oldPhoto = user.PhotoMetadata;
        if (string.IsNullOrWhiteSpace(request.UploadedPhoto?.StorageKey) || request.UploadedPhoto.StorageKey.Length > 255)
            throw new ValidationException("Avatar upload key is required.", "INVALID_AVATAR_UPLOAD");
        var confirmed = await media.ConfirmAsync(user.Id, request.UploadedPhoto.StorageKey, ct);
        if (oldPhoto?.MediaPhotoId == confirmed.PhotoId)
            return (UpdateEntityResponse<PhotoMetadata>.Success(oldPhoto, "Photo updated successfully"), null);
        if (await photoMetadataRepository.ExistsForMediaPhotoAsync(confirmed.PhotoId, ct))
            throw new ConflictException("This avatar upload has been replaced.", "AVATAR_UPLOAD_REPLACED", 409);

        var photoMetadata = PhotoMetadata.Create(
            confirmed.FileName,
            confirmed.ContentType,
            confirmed.StorageKey,
            confirmed.SizeBytes,
            confirmed.PhotoId);
        
        photoMetadataRepository.Add(photoMetadata);
        user.UpdateAvatar(photoMetadata);

        AvatarReplacedEvent? replacedEvent = null;
        if (oldPhoto != null && oldPhoto.StorageKey != confirmed.StorageKey)
        {
            replacedEvent = new AvatarReplacedEvent(user.Id, oldPhoto.MediaPhotoId, oldPhoto.StorageKey, confirmed.PhotoId);
        }

        return (
            UpdateEntityResponse<PhotoMetadata>.Success(user.PhotoMetadata!, "Photo updated successfully"), 
            replacedEvent
        );
    }
}
