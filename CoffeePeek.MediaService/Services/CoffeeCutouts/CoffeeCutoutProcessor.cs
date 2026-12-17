using System.Security.Cryptography;
using CoffeePeek.MediaService.Configuration;
using CoffeePeek.MediaService.Data;
using CoffeePeek.Shared.Kernel.Media;

namespace CoffeePeek.MediaService.Services.CoffeeCutouts;

public sealed class CoffeeCutoutProcessor(IStorageService storage, CoffeeCutoutRenderer renderer, CoffeeCutoutJobs jobs)
{
    public async Task<bool> ProcessAsync(CoffeeCutoutJob job, CancellationToken ct)
    {
        var hash = CoffeeCutoutIdentity.SourceDigest(job.SourceKey) ?? throw new InvalidDataException("Invalid source key.");
        var size = await storage.GetObjectSize(job.SourceKey, BucketType.Shop, ct);
        if (size is null or <= 0 or > 8 * 1024 * 1024) throw new InvalidDataException("Invalid source size.");
        await using var source = new CoffeeCutoutBuffer(8 * 1024 * 1024);
        await storage.CopyToAsync(job.SourceKey, BucketType.Shop, source, ct);
        var bytes = source.ToArray();
        if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != hash) throw new InvalidDataException("Source digest changed.");
        var result = await renderer.RenderAsync(bytes, ct);
        if (result.Bytes is null) return await jobs.CompleteAsync(job, result, null, "Fallback", result.FallbackReason, ct);
        var key = CoffeeCutoutIdentity.ObjectKey(hash, job.RecipeVersion, Convert.ToHexStringLower(SHA256.HashData(result.Bytes)));
        await using var image = new MemoryStream(result.Bytes, writable: false);
        await storage.Put(key, "image/webp", image, image.Length, BucketType.Shop, ct);
        await storage.MarkAsPermanent(key, BucketType.Shop, ct);
        return await jobs.CompleteAsync(job, result, key, "Ready", null, ct);
    }
}
