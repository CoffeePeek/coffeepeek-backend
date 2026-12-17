using CoffeePeek.Contract.Events.Photo;
using CoffeePeek.MediaService.Configuration;
using CoffeePeek.MediaService.Data;
using CoffeePeek.Shared.Kernel.Media;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Wolverine.EntityFrameworkCore;

namespace CoffeePeek.MediaService.Services.CoffeeCutouts;

public sealed class CoffeeCutoutJobs(MediaDbContext db, IOptions<CoffeeCutoutOptions> options,
    TimeProvider time, IDbContextOutbox outbox, ILogger<CoffeeCutoutJobs>? logger = null) : ICoffeeCutoutQueue
{
    public async Task<CoffeeCutoutJob?> EnqueueAsync(Guid photoId, string sourceKey, int priority, CancellationToken ct)
    {
        if (CoffeeCutoutIdentity.SourceDigest(sourceKey) is null || priority is < 0 or > 1)
            throw new ArgumentException("Invalid coffee cutout source.");
        var recipe = CoffeeCutoutIdentity.RecipeVersion;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "CoffeeCutoutJobs" ("Id", "PhotoId", "SourceKey", "RecipeVersion", "Status", "Priority",
                "Attempts", "NextAttemptAtUtc", "CreatedAtUtc", "UpdatedAtUtc")
            SELECT {Guid.NewGuid()}, p."Id", p."StorageKey", {recipe}, 'Pending', {priority}, 0, now(), now(), now()
            FROM "Photos" p WHERE p."Id" = {photoId} AND p."StorageKey" = {sourceKey}
                AND p."OwnerType" = 'Coffee' AND p."BucketType" = 'Shop' AND p."Status" = 'Confirmed'
            ON CONFLICT ("PhotoId", "RecipeVersion") DO UPDATE
                SET "Priority" = LEAST("CoffeeCutoutJobs"."Priority", EXCLUDED."Priority")
            """, ct);
        return await db.CoffeeCutoutJobs.AsNoTracking().SingleOrDefaultAsync(j => j.PhotoId == photoId &&
            j.SourceKey == sourceKey && j.RecipeVersion == recipe, ct);
    }

    public async Task<CoffeeCutoutJob?> ClaimAsync(CancellationToken ct)
    {
        var lease = TimeSpan.FromSeconds(options.Value.AttemptTimeoutSeconds + 30);
        var token = Guid.NewGuid();
        var rows = await db.CoffeeCutoutJobs.FromSqlInterpolated($"""
            WITH candidate AS (
                SELECT j."Id" FROM "CoffeeCutoutJobs" j JOIN "Photos" p ON p."Id" = j."PhotoId"
                WHERE j."RecipeVersion" = {CoffeeCutoutIdentity.RecipeVersion}
                  AND ((j."Status" IN ('Pending', 'RetryScheduled') AND j."NextAttemptAtUtc" <= now())
                       OR (j."Status" = 'Processing' AND j."LeaseUntilUtc" <= now()))
                  AND p."StorageKey" = j."SourceKey" AND p."Status" = 'Confirmed'
                  AND p."OwnerType" = 'Coffee' AND p."BucketType" = 'Shop'
                  AND (j."Priority" = 0 OR EXISTS (
                      SELECT 1 FROM "CoffeeCutoutBackfillItems" i JOIN "CoffeeCutoutBackfillRuns" r ON r."Id" = i."RunId"
                      WHERE i."JobId" = j."Id" AND NOT r."Paused" AND NOT r."Cancelled"))
                ORDER BY j."Priority", j."NextAttemptAtUtc", j."Id" FOR UPDATE OF j SKIP LOCKED LIMIT 1
            )
            UPDATE "CoffeeCutoutJobs" j SET "Status" = 'Processing', "LeaseToken" = {token},
                "LeaseUntilUtc" = now() + {lease}, "Attempts" = j."Attempts" + 1, "UpdatedAtUtc" = now()
            FROM candidate c WHERE j."Id" = c."Id" RETURNING j.*
            """).AsNoTracking().ToListAsync(ct);
        return rows.SingleOrDefault();
    }

    public async Task<bool> CompleteAsync(CoffeeCutoutJob job, CoffeeCutoutRenderResult? image,
        string? objectKey, string status, string? code, CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var message = new CoffeeCutoutCompletedEvent(job.Id, job.PhotoId, job.SourceKey, job.RecipeVersion,
            status, objectKey, image?.Bytes is null ? null : image.Width,
            image?.Bytes is null ? null : image.Height, image?.QualityScore, code, now);
        if (!message.IsValid()) throw new ArgumentException("Invalid coffee cutout result.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var changed = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "CoffeeCutoutJobs" j SET "Status" = {status}, "StorageKey" = {objectKey},
                "Width" = {message.Width}, "Height" = {message.Height}, "QualityScore" = {message.QualityScore},
                "FailureCode" = {code}, "LeaseToken" = NULL, "LeaseUntilUtc" = NULL, "UpdatedAtUtc" = {now}
            FROM "Photos" p WHERE j."Id" = {job.Id} AND j."Status" = 'Processing'
                AND j."LeaseToken" = {job.LeaseToken} AND j."LeaseUntilUtc" > now()
                AND p."Id" = j."PhotoId" AND p."StorageKey" = j."SourceKey"
                AND p."OwnerType" = 'Coffee' AND p."BucketType" = 'Shop' AND p."Status" = 'Confirmed'
            """, ct);
        if (changed == 0) return false;
        await outbox.PublishAsync(message);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await FlushAfterCommitAsync(outbox.FlushOutgoingMessagesAsync(), job.Id, logger, ct);
        return true;
    }

    internal static async Task FlushAfterCommitAsync(Task flushTask, Guid jobId, ILogger? logger, CancellationToken ct)
    {
        if (flushTask.IsCompleted)
        {
            await ObserveFlushAsync(flushTask, jobId, logger);
            return;
        }
        try
        {
            await flushTask.WaitAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Result and durable outbox message are already committed; observe late completion/faults safely.
            _ = ObserveFlushAsync(flushTask, jobId, logger);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            logger?.LogWarning(error, "Deferred coffee cutout outbox flush failed after commit for {JobId}.", jobId);
        }
    }

    private static async Task ObserveFlushAsync(Task flushTask, Guid jobId, ILogger? logger)
    {
        try
        {
            await flushTask;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            logger?.LogWarning(error, "Late coffee cutout outbox flush failed after commit for {JobId}.", jobId);
        }
    }

    public async Task DeferBusyAsync(CoffeeCutoutJob job, TimeSpan delay, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "CoffeeCutoutJobs" SET "Status" = 'RetryScheduled',
                "Attempts" = GREATEST(0, "Attempts" - 1), "LeaseToken" = NULL, "LeaseUntilUtc" = NULL,
                "NextAttemptAtUtc" = now() + {delay}, "FailureCode" = 'segmenter_busy', "UpdatedAtUtc" = now()
            WHERE "Id" = {job.Id} AND "Status" = 'Processing' AND "LeaseToken" = {job.LeaseToken}
                AND "LeaseUntilUtc" > now()
            """, ct);
    }

    public async Task FailAsync(CoffeeCutoutJob job, string code, bool permanent, CancellationToken ct)
    {
        if (permanent || job.Attempts >= options.Value.MaxAttempts)
        {
            await CompleteAsync(job, null, null, permanent ? "Fallback" : "Failed", code, ct);
            return;
        }
        var delay = TimeSpan.FromSeconds(Math.Min(900, 15 * Math.Pow(2, job.Attempts)));
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "CoffeeCutoutJobs" SET "Status" = 'RetryScheduled', "LeaseToken" = NULL,
                "LeaseUntilUtc" = NULL, "NextAttemptAtUtc" = now() + {delay}, "FailureCode" = {code}, "UpdatedAtUtc" = now()
            WHERE "Id" = {job.Id} AND "Status" = 'Processing' AND "LeaseToken" = {job.LeaseToken}
                AND "LeaseUntilUtc" > now()
            """, ct);
    }
}
