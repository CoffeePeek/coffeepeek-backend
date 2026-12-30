using CoffeePeek.MediaService.Configuration;
using CoffeePeek.MediaService.Data;
using CoffeePeek.MediaService.Repositories;
using CoffeePeek.MediaService.Services;
using CoffeePeek.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace CoffeePeek.MediaService.Tests;

/// <summary>The loop shared by the variant, collection cover and editorial cover cleanups.</summary>
public sealed class CleanupBatchTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task BrokenOldestCoverDoesNotStopTheOtherHundred()
    {
        await using var db = Db();
        var uploaded = DateTime.UtcNow.AddDays(-3);
        var photos = Enumerable.Range(0, 101).Select(i => Photo($"collection-covers/{i}.jpg", uploaded.AddSeconds(i))).ToArray();
        db.Photos.AddRange(photos);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        var repository = new Mock<IPhotoRepository>();
        repository.Setup(r => r.AcquireClaimLocksAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<string>>(), Ct))
            .ReturnsAsync(Mock.Of<IAsyncDisposable>());
        repository.Setup(r => r.GetClaimPhotosAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<string>>(), Ct))
            .Returns(async (Guid owner, IReadOnlyCollection<string> keys, CancellationToken ct) =>
                await db.Photos.Where(p => p.OwnerId == owner && keys.Contains(p.StorageKey)).ToListAsync(ct));
        var storage = new Mock<IStorageService>();
        // An HTTP timeout is also an OperationCanceledException, but the process itself is not stopping.
        storage.Setup(s => s.Delete(photos[0].StorageKey, BucketType.CheckIn, Ct)).ThrowsAsync(new TaskCanceledException("timeout"));
        var unit = new Mock<IUnitOfWork>();
        unit.Setup(u => u.SaveChangesAsync(Ct)).Returns(() => db.SaveChangesAsync(Ct));
        var cleanup = new CollectionCoverCleanup(db, repository.Object, storage.Object, Mock.Of<ICollectionCoverReferenceLookup>(),
            TimeProvider.System, unit.Object, NullLogger<CollectionCoverCleanup>.Instance);

        await cleanup.RunAsync(Ct);
        await cleanup.RunAsync(Ct);

        Assert.Equal(photos[0].Id, (await db.Photos.AsNoTracking().SingleAsync(Ct)).Id);
        storage.Verify(s => s.Delete(photos[0].StorageKey, BucketType.CheckIn, Ct), Times.Exactly(2));
    }

    [Fact]
    public async Task FailedItemLeavesNoUnsavedChangesForTheNextOne()
    {
        await using var db = Db();
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid() };
        await CleanupBatch.RunAsync(ids, id => id, async id =>
        {
            db.Photos.Add(Photo(id.ToString(), DateTime.UtcNow));
            if (id == ids[0]) throw new InvalidOperationException("storage failed");
            await db.SaveChangesAsync(Ct);
        }, db, NullLogger.Instance, Ct);

        Assert.Equal(ids[1].ToString(), (await db.Photos.AsNoTracking().SingleAsync(Ct)).StorageKey);
    }

    [Fact]
    public async Task ShutdownStopsTheBatch()
    {
        await using var db = Db();
        using var stop = new CancellationTokenSource();
        var cleaned = 0;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CleanupBatch.RunAsync([Guid.NewGuid(), Guid.NewGuid()], id => id, _ =>
        {
            cleaned++;
            stop.Cancel();
            stop.Token.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }, db, NullLogger.Instance, stop.Token));

        Assert.Equal(1, cleaned);
    }

    private static MediaDbContext Db() => new(new DbContextOptionsBuilder<MediaDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static PhotoMetadata Photo(string key, DateTime uploaded) => new()
    {
        Id = Guid.NewGuid(), OwnerId = Guid.NewGuid(), StorageKey = key, FileName = "cover.jpg", ContentType = "image/jpeg",
        SizeBytes = 100, BucketType = BucketType.CheckIn, UploadedAt = uploaded, Status = PhotoStatus.Pending
    };
}
