using CoffeePeek.MediaService.Data;
using CoffeePeek.Shared.Kernel.Media;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.MediaService.Services.CoffeeCutouts;

public sealed class CoffeeCutoutBackfills(MediaDbContext db, CoffeeCutoutJobs jobs,
    ICoffeeCutoutCandidateSource candidates, TimeProvider time)
{
    public const int MaxOutstandingJobsPerRun = 200;

    public async Task<Guid> CreateAsync(int batchSize, CancellationToken ct)
    {
        if (batchSize is < 1 or > 100) throw new ArgumentException("Batch size must be 1..100.");
        var now = time.GetUtcNow().UtcDateTime;
        var run = new CoffeeCutoutBackfillRun { Id = Guid.NewGuid(), BatchSize = batchSize,
            RecipeVersion = CoffeeCutoutIdentity.RecipeVersion, CreatedAtUtc = now, UpdatedAtUtc = now };
        db.CoffeeCutoutBackfillRuns.Add(run);
        await db.SaveChangesAsync(ct);
        db.Entry(run).State = EntityState.Detached;
        return run.Id;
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
        return new(CoffeeCutoutBackfillRunDto.FromEntity(run), productIds.SelectMany(x => x).Distinct().Count(),
            states.Length, counts, reasons,
            run.ScanComplete && run.MissingPhotos == 0 && states.All(j => j.Status is "Ready" or "Fallback"));
    }

    public async Task<CoffeeCutoutBackfillCommandResult> ControlAsync(Guid id, string action, CancellationToken ct)
    {
        if (action is not ("pause" or "resume" or "cancel" or "retry-failed"))
            return CoffeeCutoutBackfillCommandResult.InvalidArgument("Invalid run action.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var lockedRuns = action == "retry-failed"
            ? await LockRetryAffectedRunsAsync(id, ct)
            : await LockSingleRunListAsync(id, ct);
        var run = lockedRuns.SingleOrDefault(r => r.Id == id);
        if (run is null) return CoffeeCutoutBackfillCommandResult.NotFound();
        if (run.RecipeVersion != CoffeeCutoutIdentity.RecipeVersion)
            return CoffeeCutoutBackfillCommandResult.RecipeConflict("Recipe changed; create a new backfill run to continue.");

        switch (action)
        {
            case "pause": run.Paused = true; break;
            case "resume" when !run.Cancelled: run.Paused = false; break;
            case "cancel": run.Cancelled = true; run.Paused = true; break;
            case "retry-failed" when !run.Cancelled:
                await RetryFailedWithinCapacityAsync(id, lockedRuns.Select(r => r.Id).ToHashSet(), ct);
                break;
            default:
                return CoffeeCutoutBackfillCommandResult.InvalidArgument("Invalid run action.");
        }
        run.UpdatedAtUtc = time.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return CoffeeCutoutBackfillCommandResult.Succeeded();
    }

    public async Task<CoffeeCutoutBackfillCommandResult> AdvanceAsync(Guid id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var run = await LockAsync(id, ct);
        if (run is null) return CoffeeCutoutBackfillCommandResult.NotFound();
        if (run.Paused || run.Cancelled || run.ScanComplete) return CoffeeCutoutBackfillCommandResult.Succeeded();
        if (run.RecipeVersion != CoffeeCutoutIdentity.RecipeVersion)
            return CoffeeCutoutBackfillCommandResult.RecipeConflict("Recipe changed; create a new backfill run to continue.");

        var outstanding = await CountOutstandingAsync(id, ct);
        if (outstanding >= MaxOutstandingJobsPerRun) return CoffeeCutoutBackfillCommandResult.Succeeded();
        var limit = Math.Min(run.BatchSize, MaxOutstandingJobsPerRun - outstanding);
        var page = await candidates.ReadAsync(run.AfterPhotoId, limit, ct);
        if (page.Length > limit || page.Any(p => p is null || p.MediaPhotoId == Guid.Empty ||
            CoffeeCutoutIdentity.SourceDigest(p.SourceKey) is null || p.ProductIds is not { Length: > 0 } || p.ProductIds.Any(pid => pid == Guid.Empty)) ||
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
        return CoffeeCutoutBackfillCommandResult.Succeeded();
    }

    private async Task RetryFailedWithinCapacityAsync(Guid runId, HashSet<Guid> lockedRunIds, CancellationToken ct)
    {
        var candidateJobIds = await db.CoffeeCutoutBackfillItems.AsNoTracking()
            .Where(i => i.RunId == runId)
            .Join(db.CoffeeCutoutJobs.AsNoTracking().Where(j => j.Status == "Failed"),
                i => i.JobId, j => j.Id, (i, j) => j.Id)
            .OrderBy(jobId => jobId)
            .ToArrayAsync(ct);
        if (candidateJobIds.Length == 0) return;

        var links = await db.CoffeeCutoutBackfillItems.AsNoTracking()
            .Where(i => candidateJobIds.Contains(i.JobId))
            .Select(i => new { i.JobId, i.RunId })
            .ToArrayAsync(ct);
        var affectedRunIds = links.Select(x => x.RunId).Append(runId).Distinct().ToArray();

        var outstandingByRun = await db.CoffeeCutoutBackfillItems.AsNoTracking()
            .Where(i => affectedRunIds.Contains(i.RunId))
            .Join(db.CoffeeCutoutJobs.AsNoTracking().Where(j => j.Status == "Pending" || j.Status == "Processing" || j.Status == "RetryScheduled"),
                i => i.JobId, j => j.Id, (i, j) => i.RunId)
            .GroupBy(rid => rid)
            .Select(g => new { RunId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.RunId, x => x.Count, ct);

        var remaining = affectedRunIds.ToDictionary(
            rid => rid,
            rid => Math.Max(0, MaxOutstandingJobsPerRun - outstandingByRun.GetValueOrDefault(rid)));
        var runsByJob = links.GroupBy(x => x.JobId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.RunId).Distinct().ToArray());

        var selectedJobIds = new List<Guid>();
        foreach (var jobId in candidateJobIds)
        {
            if (remaining[runId] <= 0) break;
            if (!runsByJob.TryGetValue(jobId, out var jobRuns) || jobRuns.Length == 0) continue;
            if (jobRuns.Any(rid => !lockedRunIds.Contains(rid) || remaining.GetValueOrDefault(rid) <= 0)) continue;
            selectedJobIds.Add(jobId);
            foreach (var rid in jobRuns) remaining[rid]--;
        }

        if (selectedJobIds.Count == 0) return;
        var selectedArray = selectedJobIds.ToArray();
        var now = time.GetUtcNow().UtcDateTime;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "CoffeeCutoutJobs" j SET "Status" = 'Pending', "Attempts" = 0,
                "NextAttemptAtUtc" = now(), "FailureCode" = NULL, "UpdatedAtUtc" = {now}
            WHERE j."Id" = ANY({selectedArray}) AND j."Status" = 'Failed'
            """, ct);
    }

    private Task<int> CountOutstandingAsync(Guid runId, CancellationToken ct) =>
        db.CoffeeCutoutBackfillItems.Where(i => i.RunId == runId)
            .Join(db.CoffeeCutoutJobs.Where(j => j.Status == "Pending" || j.Status == "Processing" || j.Status == "RetryScheduled"),
                i => i.JobId, j => j.Id, (i, j) => j.Id).CountAsync(ct);

    private async Task<List<CoffeeCutoutBackfillRun>> LockSingleRunListAsync(Guid id, CancellationToken ct) =>
        await db.CoffeeCutoutBackfillRuns.FromSqlInterpolated($"SELECT * FROM \"CoffeeCutoutBackfillRuns\" WHERE \"Id\" = {id} FOR UPDATE")
            .ToListAsync(ct);

    private async Task<List<CoffeeCutoutBackfillRun>> LockRetryAffectedRunsAsync(Guid id, CancellationToken ct) =>
        await db.CoffeeCutoutBackfillRuns.FromSqlInterpolated($"""
            SELECT * FROM "CoffeeCutoutBackfillRuns"
            WHERE "Id" IN (
                SELECT i2."RunId"
                FROM "CoffeeCutoutBackfillItems" i1
                JOIN "CoffeeCutoutBackfillItems" i2 ON i2."JobId" = i1."JobId"
                JOIN "CoffeeCutoutJobs" j ON j."Id" = i1."JobId"
                WHERE i1."RunId" = {id} AND j."Status" = 'Failed'
                UNION
                SELECT {id}
            )
            ORDER BY "Id" FOR UPDATE
            """)
            .ToListAsync(ct);

    private async Task<CoffeeCutoutBackfillRun?> LockAsync(Guid id, CancellationToken ct) =>
        (await LockSingleRunListAsync(id, ct)).SingleOrDefault();
}
