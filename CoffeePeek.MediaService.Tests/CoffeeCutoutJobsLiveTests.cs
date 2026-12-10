using CoffeePeek.Contract.Dtos.Coffee;
using CoffeePeek.MediaService.Configuration;
using CoffeePeek.MediaService.Data;
using CoffeePeek.MediaService.Services.CoffeeCutouts;
using CoffeePeek.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moq;
using Wolverine.EntityFrameworkCore;
using CoffeePeek.MediaService.Services;
using CoffeePeek.Contract.Events.Photo;
using System.Security.Cryptography;

namespace CoffeePeek.MediaService.Tests;

[Trait("Category", LivePostgresServer.Category)]
public sealed class CoffeeCutoutJobsLiveTests(MediaVariantsLiveDatabase fixture) : IClassFixture<MediaVariantsLiveDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static CoffeeCutoutJobs Jobs(MediaDbContext db, int attempts = 3) => new(db,
        Options.Create(new CoffeeCutoutOptions { MaxAttempts = attempts }), TimeProvider.System, Mock.Of<IDbContextOutbox>());

    [Fact]
    public async Task EnqueueDeduplicates_ClaimExcludesPrivatePhotos_AndStaleLeaseCannotComplete()
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        await using var db = fixture.Context();
        var photo = Photo(); db.Photos.Add(photo); await db.SaveChangesAsync(Ct);
        var jobs = Jobs(db);
        var first = (await jobs.EnqueueAsync(photo.Id, photo.StorageKey, 0, Ct))!;
        Assert.Equal(first.Id, (await jobs.EnqueueAsync(photo.Id, photo.StorageKey, 0, Ct))!.Id);
        var privatePhoto = Photo(); privatePhoto.BucketType = BucketType.CheckIn;
        db.Photos.Add(privatePhoto); await db.SaveChangesAsync(Ct);
        Assert.Null(await jobs.EnqueueAsync(privatePhoto.Id, privatePhoto.StorageKey, 0, Ct));
        var claimed = (await jobs.ClaimAsync(Ct))!;
        await using var otherDb = fixture.Context();
        Assert.Null(await Jobs(otherDb).ClaimAsync(Ct));
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"CoffeeCutoutJobs\" SET \"LeaseUntilUtc\" = now() - interval '1 minute' WHERE \"Id\" = {claimed.Id}", Ct);
        var reclaimed = (await Jobs(otherDb).ClaimAsync(Ct))!;
        Assert.NotEqual(claimed.LeaseToken, reclaimed.LeaseToken);
        Assert.False(await jobs.CompleteAsync(claimed, null, null, "Fallback", "mask_area", Ct));
        Assert.True(await Jobs(otherDb).CompleteAsync(reclaimed, null, null, "Fallback", "mask_area", Ct));
        Assert.Equal("Fallback", (await jobs.EnqueueAsync(photo.Id, photo.StorageKey, 0, Ct))!.Status);
    }

    [Fact]
    public async Task TransientFailure_RetriesThenFails_AndLastAttemptCrashIsRecovered()
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        await using var db = fixture.Context();
        var photo = Photo(); db.Photos.Add(photo); await db.SaveChangesAsync(Ct);
        var jobs = Jobs(db, 2);
        await jobs.EnqueueAsync(photo.Id, photo.StorageKey, 0, Ct);
        var first = (await jobs.ClaimAsync(Ct))!;
        await jobs.FailAsync(first, "processor_unavailable", false, Ct);
        Assert.Equal("RetryScheduled", (await db.CoffeeCutoutJobs.AsNoTracking().SingleAsync(j => j.Id == first.Id, Ct)).Status);
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"CoffeeCutoutJobs\" SET \"NextAttemptAtUtc\" = now() WHERE \"Id\" = {first.Id}", Ct);
        var second = (await jobs.ClaimAsync(Ct))!;
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"CoffeeCutoutJobs\" SET \"LeaseUntilUtc\" = now() - interval '1 minute' WHERE \"Id\" = {first.Id}", Ct);
        var recovery = (await jobs.ClaimAsync(Ct))!;
        Assert.True(recovery.Attempts > 2);
        await jobs.FailAsync(recovery, "attempts_exhausted", false, Ct);
        Assert.Equal("Failed", (await db.CoffeeCutoutJobs.AsNoTracking().SingleAsync(j => j.Id == first.Id, Ct)).Status);
    }

    [Fact]
    public async Task Backfill_PausesResumesContinuesAndDeduplicatesSharedPhotosAcrossRuns()
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        await using var db = fixture.Context();
        var photos = Enumerable.Range(0, 3).Select(_ => Photo()).OrderBy(p => p.Id).ToArray();
        db.Photos.AddRange(photos); await db.SaveChangesAsync(Ct);
        var product = Guid.NewGuid();
        var inventory = new Mock<ICoffeeCutoutCandidateSource>();
        inventory.Setup(c => c.ReadAsync(It.IsAny<Guid?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid? after, int limit, CancellationToken _) => photos.Where(p => !after.HasValue || p.Id.CompareTo(after.Value) > 0)
                .Take(limit).Select(p => new CoffeeCutoutCandidate(p.Id, p.StorageKey, [product])).ToArray());
        var jobs = Jobs(db);
        var runs = new CoffeeCutoutBackfills(db, jobs, inventory.Object, TimeProvider.System);
        var run = await runs.CreateAsync(2, Ct);
        await runs.AdvanceAsync(run.Id, Ct);
        Assert.Null(run.AfterPhotoId);
        await runs.ControlAsync(run.Id, "resume", Ct);
        await runs.AdvanceAsync(run.Id, Ct);
        Assert.Equal(2, (await runs.StatusAsync(run.Id, Ct))!.UniquePhotos);
        await runs.ControlAsync(run.Id, "pause", Ct);
        Assert.Null(await jobs.ClaimAsync(Ct));
        // A new daily import promotes the shared pending job even if its archive run is paused.
        await jobs.EnqueueAsync(photos[0].Id, photos[0].StorageKey, 0, Ct);
        var promoted = (await jobs.ClaimAsync(Ct))!;
        Assert.Equal(photos[0].Id, promoted.PhotoId);
        await jobs.CompleteAsync(promoted, null, null, "Fallback", "mask_area", Ct);
        await runs.ControlAsync(run.Id, "resume", Ct);
        await runs.AdvanceAsync(run.Id, Ct);
        for (var i = 0; i < 2; i++)
        {
            var job = (await jobs.ClaimAsync(Ct))!;
            await jobs.CompleteAsync(job, null, null, "Fallback", "fragmented_mask", Ct);
        }
        var status = (await runs.StatusAsync(run.Id, Ct))!;
        Assert.True(status.Complete); Assert.Equal(3, status.UniquePhotos); Assert.Equal(1, status.Products);
        Assert.Equal(3, status.Jobs["Fallback"]);
        var again = await runs.CreateAsync(100, Ct);
        await runs.ControlAsync(again.Id, "resume", Ct); await runs.AdvanceAsync(again.Id, Ct);
        Assert.True((await runs.StatusAsync(again.Id, Ct))!.Complete);
        Assert.Equal(3, await db.CoffeeCutoutJobs.CountAsync(j => photos.Select(p => p.Id).Contains(j.PhotoId), Ct));
        await runs.ControlAsync(again.Id, "cancel", Ct);
        await Assert.ThrowsAsync<ArgumentException>(() => runs.ControlAsync(again.Id, "resume", Ct));
    }

    [Fact]
    public async Task Processor_VerifiesOriginalAndStoresWebpBeforePublishingReady()
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        await using var db = fixture.Context();
        var bytes = CoffeeCutoutRendererTests.Source(true);
        var photo = Photo(); photo.StorageKey = "coffees/" + Convert.ToHexStringLower(SHA256.HashData(bytes)) + ".png";
        photo.SizeBytes = bytes.Length; db.Photos.Add(photo); await db.SaveChangesAsync(Ct);
        var outbox = new Mock<IDbContextOutbox>();
        var jobs = new CoffeeCutoutJobs(db, Options.Create(new CoffeeCutoutOptions()), TimeProvider.System, outbox.Object);
        await jobs.EnqueueAsync(photo.Id, photo.StorageKey, 0, Ct);
        var job = (await jobs.ClaimAsync(Ct))!;
        var storage = new Mock<IStorageService>(MockBehavior.Strict);
        storage.Setup(s => s.GetObjectSize(photo.StorageKey, BucketType.Shop, It.IsAny<CancellationToken>())).ReturnsAsync(bytes.Length);
        storage.Setup(s => s.CopyToAsync(photo.StorageKey, BucketType.Shop, It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .Returns((string _, BucketType _, Stream stream, CancellationToken ct) => stream.WriteAsync(bytes, ct).AsTask());
        byte[]? artifact = null;
        storage.Setup(s => s.Put(It.IsAny<string>(), "image/webp", It.IsAny<Stream>(), It.IsAny<long>(), BucketType.Shop, It.IsAny<CancellationToken>()))
            .Returns(async (string _, string _, Stream stream, long _, BucketType _, CancellationToken ct) =>
            { using var target = new MemoryStream(); await stream.CopyToAsync(target, ct); artifact = target.ToArray(); });
        storage.Setup(s => s.MarkAsPermanent(It.IsAny<string>(), BucketType.Shop, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var renderer = new CoffeeCutoutRenderer(Mock.Of<ICoffeeBackgroundSegmenter>(MockBehavior.Strict));
        Assert.True(await new CoffeeCutoutProcessor(storage.Object, renderer, jobs).ProcessAsync(job, Ct));
        Assert.NotNull(artifact);
        var ready = await db.CoffeeCutoutJobs.AsNoTracking().SingleAsync(j => j.Id == job.Id, Ct);
        Assert.Equal("Ready", ready.Status); Assert.EndsWith(Convert.ToHexStringLower(SHA256.HashData(artifact)) + ".webp", ready.StorageKey);
        var message = outbox.Invocations.SelectMany(i => i.Arguments).OfType<CoffeeCutoutCompletedEvent>().Single();
        Assert.True(message.IsValid()); Assert.Equal(ready.StorageKey, message.StorageKey);
        Assert.Equal("Ready", (await jobs.EnqueueAsync(photo.Id, photo.StorageKey, 0, Ct))!.Status);
        Assert.Null(await jobs.ClaimAsync(Ct));
    }

    [Fact]
    public async Task Backfill_RetriesFailedExplicitly_AndReportsMissingOriginalsWithoutFalseCompletion()
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        await using var db = fixture.Context();
        var photo = Photo(); db.Photos.Add(photo); await db.SaveChangesAsync(Ct);
        var inventory = new Mock<ICoffeeCutoutCandidateSource>();
        inventory.Setup(c => c.ReadAsync(null, 10, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new(photo.Id, photo.StorageKey, [Guid.NewGuid()])]);
        var jobs = Jobs(db, 1);
        var runs = new CoffeeCutoutBackfills(db, jobs, inventory.Object, TimeProvider.System);
        var run = await runs.CreateAsync(10, Ct);
        await runs.ControlAsync(run.Id, "resume", Ct); await runs.AdvanceAsync(run.Id, Ct);
        var failed = (await jobs.ClaimAsync(Ct))!;
        await jobs.FailAsync(failed, "processor_unavailable", false, Ct);
        Assert.False((await runs.StatusAsync(run.Id, Ct))!.Complete);
        Assert.Equal(1, (await runs.StatusAsync(run.Id, Ct))!.Jobs["Failed"]);
        await runs.ControlAsync(run.Id, "retry-failed", Ct);
        var retry = (await jobs.ClaimAsync(Ct))!;
        Assert.Equal(1, retry.Attempts);
        await jobs.CompleteAsync(retry, null, null, "Fallback", "mask_area", Ct);
        Assert.True((await runs.StatusAsync(run.Id, Ct))!.Complete);
        var missingPhoto = Photo(); // Intentionally absent from Media.
        inventory.Setup(c => c.ReadAsync(null, 10, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new(missingPhoto.Id, missingPhoto.StorageKey, [Guid.NewGuid()])]);
        var missing = await runs.CreateAsync(10, Ct);
        await runs.ControlAsync(missing.Id, "resume", Ct); await runs.AdvanceAsync(missing.Id, Ct);
        var status = (await runs.StatusAsync(missing.Id, Ct))!;
        Assert.Equal(1, status.Run.MissingPhotos); Assert.False(status.Complete); Assert.True(status.Run.ScanComplete);
    }

    [Fact]
    public async Task ConcurrentAdvance_SerializesCheckpointWithoutDuplicatingItems()
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        await using var seed = fixture.Context();
        var photos = Enumerable.Range(0, 2).Select(_ => Photo()).OrderBy(p => p.Id).ToArray();
        seed.Photos.AddRange(photos); await seed.SaveChangesAsync(Ct);
        var inventory = new Mock<ICoffeeCutoutCandidateSource>();
        inventory.Setup(c => c.ReadAsync(It.IsAny<Guid?>(), 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid? after, int _, CancellationToken _) => photos.Where(p => !after.HasValue || p.Id.CompareTo(after.Value) > 0)
                .Take(1).Select(p => new CoffeeCutoutCandidate(p.Id, p.StorageKey, [Guid.NewGuid()])).ToArray());
        var initial = new CoffeeCutoutBackfills(seed, Jobs(seed), inventory.Object, TimeProvider.System);
        var run = await initial.CreateAsync(1, Ct); await initial.ControlAsync(run.Id, "resume", Ct);
        await using var a = fixture.Context(); await using var b = fixture.Context();
        var first = new CoffeeCutoutBackfills(a, Jobs(a), inventory.Object, TimeProvider.System);
        var second = new CoffeeCutoutBackfills(b, Jobs(b), inventory.Object, TimeProvider.System);
        await Task.WhenAll(first.AdvanceAsync(run.Id, Ct), second.AdvanceAsync(run.Id, Ct));
        Assert.Equal(2, await seed.CoffeeCutoutBackfillItems.CountAsync(i => i.RunId == run.Id, Ct));
        Assert.Equal(photos[^1].Id, (await seed.CoffeeCutoutBackfillRuns.AsNoTracking().SingleAsync(r => r.Id == run.Id, Ct)).AfterPhotoId);
        await initial.ControlAsync(run.Id, "cancel", Ct); // Do not leave active archive work for other tests in this fixture.
    }

    internal static PhotoMetadata Photo()
    {
        var id = Guid.NewGuid();
        return new() { Id = id, FileName = "pack.png", StorageKey = "coffees/" + id.ToString("N") + id.ToString("N") + ".png",
            ContentType = "image/png", SizeBytes = 100, UploadedAt = DateTime.UtcNow,
            Status = PhotoStatus.Confirmed, OwnerType = OwnerType.Coffee, BucketType = BucketType.Shop };
    }
}
