using CoffeePeek.MediaService.Commands;
using CoffeePeek.MediaService.Configuration;
using CoffeePeek.MediaService.Data;
using CoffeePeek.MediaService.Repositories;
using CoffeePeek.MediaService.Responses;
using CoffeePeek.MediaService.Services;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Response;

namespace CoffeePeek.MediaService.Handlers;

public static class GenerateAvatarUploadHandler
{
    public static async Task<Response<GenerateUploadUrlResponse>> Handle(
        GenerateAvatarUploadCommand command,
        IStorageService storageService,
        IPhotoRepository repository,
        CancellationToken ct)
    {
        if (command.SizeBytes is <= 0 or > ConfirmAvatarUploadHandler.MaxSizeBytes)
            throw new ValidationException("Avatar size must be between 1 byte and 5 MiB.");
        if (string.IsNullOrWhiteSpace(command.FileName) || command.FileName.Length > 255
            || !ConfirmAvatarUploadHandler.IsAllowedContentType(command.ContentType))
            throw new ValidationException("An avatar image and its file name are required.");

        var presigned = await storageService
            .GetPresignedUploadUrl(command.FileName, command.ContentType, BucketType.User, ct, AvatarPhotoStorageKey.UploadPrefix);

        var metadata = PhotoMetadata.Pending(
            command.FileName, command.ContentType, presigned.StorageKey,
            command.SizeBytes, BucketType.User, OwnerType.User, command.OwnerId);

        repository.Add(metadata);

        return Response<GenerateUploadUrlResponse>.Success(
            new GenerateUploadUrlResponse(metadata.Id, presigned.Url, metadata.StorageKey));
    }
}
