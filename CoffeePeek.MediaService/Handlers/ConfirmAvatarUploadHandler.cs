using System.Net;
using CoffeePeek.Contract.Dtos.Avatars;
using CoffeePeek.MediaService.Configuration;
using CoffeePeek.MediaService.Data;
using CoffeePeek.MediaService.Repositories;
using CoffeePeek.MediaService.Services;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Response;
using Minio.Exceptions;

namespace CoffeePeek.MediaService.Handlers;

public sealed class ConfirmAvatarUploadHandler(IPhotoRepository repository, IStorageService storage, IUnitOfWork unitOfWork)
{
    internal const int MaxSizeBytes = 5 * 1024 * 1024;

    internal static bool IsAllowedContentType(string? contentType) => contentType?.ToLowerInvariant() is
        "image/jpeg" or "image/png" or "image/gif" or "image/webp" or "image/bmp" or "image/avif";

    public async Task<Response<ConfirmedAvatarDto>> ConfirmAsync(ConfirmAvatarUploadRequest request, Guid ownerId, CancellationToken ct)
    {
        var key = request.StorageKey;
        if (ownerId == Guid.Empty || string.IsNullOrWhiteSpace(key) || key.Length > 255) return Invalid();

        await using var locks = await repository.AcquireClaimLocksAsync(ownerId, [key], ct);
        var matches = await repository.GetClaimPhotosAsync(ownerId, [key], ct);
        var photo = matches.Count == 1 ? matches[0] : null;
        if (photo == null || photo.OwnerId != ownerId || photo.BucketType != BucketType.User || photo.OwnerType != OwnerType.User)
            return Invalid();
        if (photo.Status is PhotoStatus.PendingDeletion or PhotoStatus.Deleted)
            return Response<ConfirmedAvatarDto>.Error(HttpStatusCode.Conflict, "This avatar upload has been replaced.");
        if (photo.Status == PhotoStatus.Confirmed && photo.StorageKey.StartsWith(AvatarPhotoStorageKey.ConfirmedPrefix, StringComparison.Ordinal))
            return await storage.GetObjectSize(photo.StorageKey, BucketType.User, ct) == photo.SizeBytes ? Success(photo) : Invalid();
        if (photo.IsExpired) return Invalid();

        var size = await storage.GetObjectSize(key, BucketType.User, ct);
        if (size is null or <= 0 or > MaxSizeBytes) return Invalid();
        var bytes = new byte[(int)size.Value];
        using var stream = new MemoryStream(bytes, writable: true);
        try { await storage.CopyToAsync(key, BucketType.User, stream, ct); }
        catch (Exception ex) when (ex is NotSupportedException or ObjectNotFoundException) { return Invalid(); }
        var format = bytes.AsSpan().StartsWith("BM"u8) ? ("image/bmp", "bmp") : CoffeePhotoFormat.Detect(bytes);
        if (stream.Position != size || format == null || !OwnershipEvidenceImage.IsValid(bytes)) return Invalid();

        // The presigned PUT can still change the original key. Account serves the verified copy.
        var (contentType, extension) = format.Value;
        var permanentKey = AvatarPhotoStorageKey.Confirmed(photo.Id, extension);
        stream.Position = 0;
        await storage.Put(permanentKey, contentType, stream, size.Value, BucketType.User, ct);
        await storage.MarkAsPermanent(permanentKey, BucketType.User, ct);
        photo.OriginalStorageKey ??= photo.StorageKey;
        photo.StorageKey = permanentKey;
        photo.ContentType = contentType;
        photo.SizeBytes = size.Value;
        photo.Status = PhotoStatus.Confirmed;
        await unitOfWork.SaveChangesAsync(ct);
        return Success(photo);
    }

    private static Response<ConfirmedAvatarDto> Success(PhotoMetadata photo) =>
        Response<ConfirmedAvatarDto>.Success(new(photo.Id, photo.StorageKey, photo.FileName, photo.ContentType, photo.SizeBytes));

    private static Response<ConfirmedAvatarDto> Invalid() =>
        Response<ConfirmedAvatarDto>.Error(HttpStatusCode.BadRequest, "Avatar upload was not found, complete or valid.");
}
