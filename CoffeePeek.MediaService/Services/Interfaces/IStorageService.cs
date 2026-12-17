using CoffeePeek.MediaService.Configuration;
using CoffeePeek.MediaService.Data;

namespace CoffeePeek.MediaService.Services;

public interface IStorageService
{
    Task Put(string storageKey, string contentType, Stream stream, long sizeBytes, BucketType bucketType, CancellationToken ct = default);
    Task<PresignedPhotoMetaData> GetPresignedUploadUrl(
        string fileName,
        string contentType,
        BucketType bucketType,
        CancellationToken ct = default,
        string? keyPrefix = null);

    /// <summary>Refreshes a pending editorial reservation's fixed private upload key.</summary>
    Task<PresignedPhotoMetaData> GetEditorialCoverUploadUrlAsync(Guid photoId, string contentType,
        CancellationToken ct = default);

    Task MarkAsTemporary(string storageKey, BucketType bucketType, CancellationToken ct = default);

    Task MarkAsPermanent(string storageKey, BucketType bucketType, CancellationToken ct = default);

    /// <summary>Size in bytes of the stored object, or null when the object does not exist.</summary>
    Task<long?> GetObjectSize(string storageKey, BucketType bucketType, CancellationToken ct = default);
    Task Delete(string oldStorageKey, BucketType bucketType, CancellationToken ct = default);
    Task EnsureCheckInBucketPrivateAsync(CancellationToken ct = default);
    Task<bool> IsCheckInBucketPrivateAsync(CancellationToken ct = default);
    Task<string> MoveToCheckInStorageAsync(string key, Guid photoId, CancellationToken ct = default,
        BucketType sourceBucket = BucketType.Shop);
    /// <summary>Copies a shelf-bag upload to an immutable private key (shelf-bags/{photoId:N}.ext), marks it permanent and removes the upload.</summary>
    Task<string> SealShelfBagObjectAsync(string key, Guid photoId, CancellationToken ct = default);
    Task<string> SealCollectionCoverObjectAsync(string key, Guid photoId, CancellationToken ct = default);
    Task CopyToAsync(string key, BucketType bucket, Stream destination, CancellationToken ct = default);
}
