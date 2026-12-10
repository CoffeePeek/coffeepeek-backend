using CoffeePeek.MediaService.Data;
using CoffeePeek.Shared.Kernel.Media;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.MediaService.Services.CoffeeCutouts;

public sealed class CoffeeCutoutBackfills(MediaDbContext db, CoffeeCutoutJobs jobs,
    ICoffeeCutoutCandidateSource candidates, TimeProvider time)
{
    public async Task<CoffeeCutoutBackfillRun> CreateAsync(int batchSize, CancellationToken ct)
    {
        if (batchSize is < 1 or > 100) throw new ArgumentException("Batch size must be 1..100.");
        var now = time.GetUtcNow().UtcDateTime;
        var run = new CoffeeCutoutBackfillRun { Id = Guid.NewGuid(), BatchSize = batchSize,
            RecipeVersion = CoffeeCutoutIdentity.RecipeVersion, CreatedAtUtc = now, UpdatedAtUtc = now };
        db.CoffeeCutoutBackfillRuns.Add(run);
        await db.SaveChangesAsync(ct);
        return run;
    }

    public async Task<CoffeeCutoutBackfillStatus?> StatusAsync(Guid id, CancellationToken ct)
    {
        var run = await db.CoffeeCutoutBackfillRuns.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, ct);
        if (run is null) return null;
        var items = db.CoffeeCutoutBackfillItems.AsNoTracking().Where(i => i.RunId == id);
        var states = await items.Join(db.CoffeeCutoutJobs, i => i.JobId, j => j.Id, (i, j) =>
            new { j.Status, j.FailureCode }).ToArrayAsync(ct);
        var productIds = await items.Select(i => i.ProductIds).ToArrayAsync(ct);
        var counts = new[] { "Pending", "Processing", "RetryScheduled", "Ready", "Fallback", "Failed" }
            .ToDictionary(s => s, s => states.Count(j => j.Status == s));
        var reasons = states.Where(j => j.FailureCode != null).GroupBy(j => j.FailureCode!)
            .ToDictionary(g => g.Key, g => g.Count());
        return new(run, productIds.SelectMany(x => x).Distinct().Count(), states.Length, counts, reasons,
            run.ScanComplete && run.MissingPhotos == 0 && states.All(j => j.Status is "Ready" or "Fallback"));
    }

    public async Task<CoffeeCutoutBackfillRun?> ControlAsync(Guid id, string action, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var run = await LockAsync(id, ct);
        if (run is null) return null;
        if (run.RecipeVersion != CoffeeCutoutIdentity.RecipeVersion) throw new InvalidOperationException("Recipe changed; create another run.");
        switch (action)
        {
            case "pause": run.Paused = true; break;
            case "resume" when !run.Cancelled: run.Paused = false; break;
            case "cancel": run.Cancelled = true; run.Paused = true; break;
            case "retry-failed" when !run.Cancelled:
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    UPDATE "CoffeeCutoutJobs" j SET "Status" = 'Pending', "Attempts" = 0,
                        "NextAttemptAtUtc" = now(), "FailureCode" = NULL
                    WHERE j."Status" = 'Failed' AND EXISTS (SELECT 1 FROM "CoffeeCutoutBackfillItems" i
                        WHERE i."RunId" = {id} AND i."JobId" = j."Id")
                    """, ct);
                break;
            default: throw new ArgumentException("Invalid run action.");
        }
        run.UpdatedAtUtc = time.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return run;
    }

    public async Task<CoffeeCutoutBackfillRun?> AdvanceAsync(Guid id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var run = await LockAsync(id, ct);
        if (run is null) return null;
        if (run.Paused || run.Cancelled || run.ScanComplete) return run;
        if (run.RecipeVersion != CoffeeCutoutIdentity.RecipeVersion) throw new InvalidOperationException("Recipe changed.");
        var outstanding = await db.CoffeeCutoutBackfillItems.Where(i => i.RunId == id)
            .Join(db.CoffeeCutoutJobs.Where(j => j.Status == "Pending" || j.Status == "Processing" || j.Status == "RetryScheduled"),
                i => i.JobId, j => j.Id, (i, j) => j.Id).CountAsync(ct);
        if (outstanding >= 200) return run;
        var limit = Math.Min(run.BatchSize, 200 - outstanding);
        var page = await candidates.ReadAsync(run.AfterPhotoId, limit, ct);
        if (page.Length > limit || page.Any(p => p is null || p.MediaPhotoId == Guid.Empty ||
            CoffeeCutoutIdentity.SourceDigest(p.SourceKey) is null || p.ProductIds is not { Length: > 0 } || p.ProductIds.Any(id => id == Guid.Empty)) ||
            page.Select(p => p.MediaPhotoId).Distinct().Count() != page.Length)
            throw new InvalidDataException("Invalid coffee cutout inventory.");
        // PostgreSQL uuid ordering matches Guid.CompareTo by numeric UUID fields, not Guid.ToByteArray order.
        var previous = run.AfterPhotoId;
        foreach (var candidate in page)
        {
            if (previous.HasValue && candidate.MediaPhotoId.CompareTo(previous.Value) <= 0)
                throw new InvalidDataException("Coffee cutout cursor did not advance.");
            var job = await jobs.EnqueueAsync(candidate.MediaPhotoId, candidate.SourceKey, 1, ct);
            if (job is null) run.MissingPhotos++;
            else db.CoffeeCutoutBackfillItems.Add(new() { RunId = id, PhotoId = candidate.MediaPhotoId,
                JobId = job.Id, ProductIds = candidate.ProductIds.Distinct().ToArray() });
            previous = candidate.MediaPhotoId;
        }
        if (page.Length > 0) run.AfterPhotoId = page[^1].MediaPhotoId;
        run.ScanComplete = page.Length < limit;
        run.UpdatedAtUtc = time.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return run;
    }

    private async Task<CoffeeCutoutBackfillRun?> LockAsync(Guid id, CancellationToken ct) =>
        (await db.CoffeeCutoutBackfillRuns.FromSqlInterpolated($"SELECT * FROM \"CoffeeCutoutBackfillRuns\" WHERE \"Id\" = {id} FOR UPDATE")
            .ToListAsync(ct)).SingleOrDefault();
}
