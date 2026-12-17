using CoffeePeek.Contract.Dtos.EditorialCollections;
using CoffeePeek.MediaService.Configuration;
using CoffeePeek.MediaService.Data;
using System.Text.Json;

namespace CoffeePeek.MediaService.Services;

/// <summary>Immutable private source and derived objects. Only committed editorial revisions make them permanent.</summary>
public sealed class EditorialCoverObjects(IStorageService storage)
{
    public async Task<byte[]?> ReadAsync(string key, CancellationToken ct)
    {
        var size = await storage.GetObjectSize(key, BucketType.CheckIn, ct);
        if (size is null or <= 0 or > PrivateCardPhotoValidation.MaxSizeBytes) return null;
        var bytes = new byte[(int)size.Value];
        using var destination = new MemoryStream(bytes, writable: true);
        try { await storage.CopyToAsync(key, BucketType.CheckIn, destination, ct); }
        catch (NotSupportedException) { return null; }
        return destination.Position == size ? bytes : null;
    }

    public async Task<bool> PrepareAsync(PhotoMetadata photo, CancellationToken ct)
    {
        await storage.EnsureCheckInBucketPrivateAsync(ct);
        var sourceKey = EditorialCoverStorageKey.Source(photo.Id);
        var bytes = await ReadAsync(sourceKey, ct) ?? await ReadAsync(photo.OriginalStorageKey ?? photo.StorageKey, ct);
        var contentType = bytes == null ? null : PrivateCardPhotoValidation.Inspect(bytes);
        if (bytes == null || contentType == null) return false;
        var crop = photo.EditorialCropJson == null ? null : JsonSerializer.Deserialize<EditorialCoverCrop>(photo.EditorialCropJson);
        var card = EditorialCoverRendering.Render(bytes, crop, 1200);
        var thumbnail = EditorialCoverRendering.Render(bytes, crop, 360);
        if (card == null || thumbnail == null || card.Length > PrivateCardPhotoValidation.MaxSizeBytes) return false;
        await PutTemporaryAsync(sourceKey, contentType, bytes, ct);
        await PutTemporaryAsync(EditorialCoverStorageKey.Card(photo.Id), "image/jpeg", card, ct);
        await PutTemporaryAsync(EditorialCoverStorageKey.Thumbnail(photo.Id), "image/jpeg", thumbnail, ct);
        photo.EditorialSourceContentType = contentType;
        photo.OriginalStorageKey ??= photo.StorageKey;
        photo.StorageKey = EditorialCoverStorageKey.Card(photo.Id);
        photo.ContentType = "image/jpeg";
        photo.SizeBytes = card.Length;
        photo.CollectionCoverValidatedAtUtc = DateTime.UtcNow;
        await storage.Delete(photo.OriginalStorageKey, BucketType.CheckIn, ct);
        return true;
    }

    private async Task PutTemporaryAsync(string key, string type, byte[] bytes, CancellationToken ct)
    {
        // Keep the first sealed object when a storage write succeeded before a metadata save failed.
        if (await storage.GetObjectSize(key, BucketType.CheckIn, ct) != null) return;
        using var input = new MemoryStream(bytes, writable: false);
        await storage.Put(key, type, input, bytes.Length, BucketType.CheckIn, ct);
        await storage.MarkAsTemporary(key, BucketType.CheckIn, ct);
    }

    public async Task ConfirmAsync(PhotoMetadata photo, CancellationToken ct)
    {
        foreach (var key in Keys(photo.Id)) await storage.MarkAsPermanent(key, BucketType.CheckIn, ct);
        if (photo.OriginalStorageKey is { } original) await storage.Delete(original, BucketType.CheckIn, ct);
        photo.Status = PhotoStatus.Confirmed;
    }

    public async Task DeleteAsync(PhotoMetadata photo, CancellationToken ct)
    {
        foreach (var key in Keys(photo.Id).Append(photo.OriginalStorageKey ?? photo.StorageKey).Distinct())
            await storage.Delete(key, BucketType.CheckIn, ct);
    }

    private static string[] Keys(Guid id) =>
        [EditorialCoverStorageKey.Source(id), EditorialCoverStorageKey.Card(id), EditorialCoverStorageKey.Thumbnail(id)];
}
