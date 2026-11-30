using CoffeePeek.MediaService.Data;
using Microsoft.EntityFrameworkCore;
using System.Buffers.Binary;
using Npgsql;
using CoffeePeek.Contract.Dtos.ShopPhotos;

namespace CoffeePeek.MediaService.Repositories;

public class PhotoRepository(MediaDbContext dbContext) : IPhotoRepository
{
    public void AddEvidenceBinding(Guid photoId, Guid claimId) =>
        dbContext.OwnershipEvidenceBindings.Add(new() { PhotoId = photoId, ClaimId = claimId });

    public Task<bool> HasEvidenceBindingAsync(Guid photoId, Guid claimId, CancellationToken ct = default) =>
        dbContext.OwnershipEvidenceBindings.AnyAsync(x => x.PhotoId == photoId && x.ClaimId == claimId, ct);

    private readonly DbSet<PhotoMetadata> _repository = dbContext.Photos;

    public void Add(PhotoMetadata metadata)
    {
        _repository.Add(metadata);
    }

    public void AddRange(IEnumerable<PhotoMetadata> photoMetadatas)
    {
        _repository.AddRange(photoMetadatas);
    }

    public Task<PhotoMetadata?> GetByIdAsync(Guid photoId, CancellationToken ct = default)
    {
        return _repository.FirstOrDefaultAsync(x => x.Id == photoId, ct);
    }

    public Task<List<PhotoMetadata>> GetByStorageKeysAsync(
        Guid ownerId,
        IReadOnlyCollection<string> storageKeys,
        CancellationToken ct = default)
    {
        return _repository
            .Where(x => x.OwnerId == ownerId && (storageKeys.Contains(x.StorageKey)
                || (x.OriginalStorageKey != null && storageKeys.Contains(x.OriginalStorageKey))))
            .ToListAsync(ct);
    }

    public async Task<bool> TryClaimAsync(Guid photoId, Guid ownerId, Guid checkInId, CancellationToken ct = default)
    {
        var expiry = DateTime.UtcNow.AddHours(-24);
        return await _repository.Where(p => p.Id == photoId && p.OwnerId == ownerId
                && p.OwnerType != OwnerType.OwnershipEvidence && p.OwnerType != OwnerType.EditorialCollection && p.OwnershipClaimId == null
                && p.ShopAttachmentId == null && p.ShelfBagId == null && p.CollectionId == null
                && !p.StorageKey.StartsWith("collection-covers/")
                && ((p.CheckInId == null && p.Status == PhotoStatus.Pending && p.UploadedAt >= expiry)
                    || (p.CheckInId == checkInId && (p.Status == PhotoStatus.Pending || p.Status == PhotoStatus.Confirmed))))
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.CheckInId, checkInId)
                .SetProperty(p => p.ClaimedAtUtc, DateTime.UtcNow), ct) == 1;
    }

    public async Task<bool> TryClaimShopBatchAsync(IReadOnlyList<Guid> photoIds, Guid ownerId, Guid shopId,
        ShopPhotoAttachmentKind kind, CancellationToken ct = default)
    {
        var expiry = DateTime.UtcNow.AddHours(-24);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
        foreach (var photoId in photoIds)
        {
            var affected = await _repository.Where(p => p.Id == photoId && p.OwnerId == ownerId
                && p.BucketType == Configuration.BucketType.Shop && p.CheckInId == null
                && ((p.ShopAttachmentId == null && p.Status == PhotoStatus.Pending && p.UploadedAt >= expiry)
                    || (p.ShopAttachmentId == shopId && p.ShopAttachmentKind == kind
                        && (p.Status == PhotoStatus.Pending || p.Status == PhotoStatus.Confirmed))))
                .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.ShopAttachmentId, shopId)
                    .SetProperty(p => p.ShopAttachmentKind, kind)
                    .SetProperty(p => p.ClaimedAtUtc, DateTime.UtcNow), ct);
            if (affected == 1) continue;
            await transaction.RollbackAsync(ct);
            return false;
        }
        await transaction.CommitAsync(ct);
        return true;
    }

    public async Task<IAsyncDisposable> AcquireClaimLocksAsync(Guid ownerId, IReadOnlyCollection<string> storageKeys, CancellationToken ct = default)
    {
        // Keep one PostgreSQL session throughout lookup, durable reservation, storage work and final save.
        // Session locks preserve already committed reservations when a later step fails.
        await dbContext.Database.OpenConnectionAsync(ct);
        var lease = new ClaimLocks(dbContext);
        try
        {
            var ids = await _repository.AsNoTracking().Where(p => p.OwnerId == ownerId
                    && (storageKeys.Contains(p.StorageKey) || (p.OriginalStorageKey != null && storageKeys.Contains(p.OriginalStorageKey))))
                .Select(p => p.Id).ToArrayAsync(ct);
            var lockKeys = ids.Select(id => BinaryPrimitives.ReadInt64LittleEndian(id.ToByteArray())).Distinct().Order().ToArray();
            foreach (var lockKey in lockKeys)
                await dbContext.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_lock({lockKey})", ct);
            return lease;
        }
        catch
        {
            await lease.DisposeAsync();
            throw;
        }
    }

    public async Task<List<PhotoMetadata>> GetClaimPhotosAsync(Guid ownerId, IReadOnlyCollection<string> storageKeys, CancellationToken ct = default)
    {
        var photos = await GetByStorageKeysAsync(ownerId, storageKeys, ct);
        foreach (var photo in photos) await dbContext.Entry(photo).ReloadAsync(ct);
        return photos.Where(p => p.OwnerId == ownerId && (storageKeys.Contains(p.StorageKey)
            || (p.OriginalStorageKey != null && storageKeys.Contains(p.OriginalStorageKey)))).ToList();
    }

    public Task LockPhotoForTransactionAsync(Guid photoId, CancellationToken ct)
    {
        if (!dbContext.Database.IsNpgsql()) return Task.CompletedTask;
        if (dbContext.Database.CurrentTransaction == null)
            throw new InvalidOperationException("An active transaction is required to lock a photo.");
        var lockKey = BinaryPrimitives.ReadInt64LittleEndian(photoId.ToByteArray());
        return dbContext.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockKey})", ct);
    }

    private sealed class ClaimLocks(MediaDbContext context) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try { await context.Database.ExecuteSqlRawAsync("SELECT pg_advisory_unlock_all()", CancellationToken.None); }
            catch
            {
                // Never return a session with an ambiguous lock acquisition/unlock to the pool.
                if (context.Database.GetDbConnection() is NpgsqlConnection connection) NpgsqlConnection.ClearPool(connection);
                throw;
            }
            finally { await context.Database.CloseConnectionAsync(); }
        }
    }

    public Task ReleaseClaimAsync(Guid ownerId, Guid checkInId, CancellationToken ct = default) =>
        _repository.Where(p => p.OwnerId == ownerId && p.CheckInId == checkInId && p.Status == PhotoStatus.Pending)
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.CheckInId, (Guid?)null)
                .SetProperty(p => p.ClaimedAtUtc, (DateTime?)null), ct);

    public Task<PhotoMetadata?> GetCheckInPhotoAsync(Guid checkInId, Guid photoId, Guid ownerId, CancellationToken ct = default) =>
        _repository.AsNoTracking().FirstOrDefaultAsync(p => p.Id == photoId && p.CheckInId == checkInId
            && p.OwnerId == ownerId && p.BucketType == Configuration.BucketType.CheckIn
            && (p.Status == PhotoStatus.Pending || p.Status == PhotoStatus.Confirmed), ct);

    public async Task<bool> TryClaimShelfBagAsync(Guid photoId, Guid ownerId, Guid bagId, CancellationToken ct = default)
    {
        var expiry = DateTime.UtcNow.AddHours(-24);
        return await _repository.Where(p => p.Id == photoId && p.OwnerId == ownerId
                && p.BucketType == Configuration.BucketType.CheckIn && p.CheckInId == null && p.ShopAttachmentId == null
                && p.CollectionId == null
                && p.OwnerType != OwnerType.OwnershipEvidence && p.OwnershipClaimId == null
                && ((p.ShelfBagId == null && p.Status == PhotoStatus.Pending && p.UploadedAt >= expiry)
                    || (p.ShelfBagId == bagId && (p.Status == PhotoStatus.Pending || p.Status == PhotoStatus.Confirmed))))
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.ShelfBagId, bagId)
                .SetProperty(p => p.ClaimedAtUtc, DateTime.UtcNow), ct) == 1;
    }

    public Task<PhotoMetadata?> GetShelfBagPhotoAsync(Guid bagId, Guid photoId, Guid ownerId, CancellationToken ct = default) =>
        _repository.AsNoTracking().FirstOrDefaultAsync(p => p.Id == photoId && p.ShelfBagId == bagId
            && p.OwnerId == ownerId && p.BucketType == Configuration.BucketType.CheckIn
            && p.Status == PhotoStatus.Confirmed, ct);

    public async Task<bool> TryClaimCollectionCoverAsync(Guid photoId, Guid ownerId, Guid collectionId, CancellationToken ct = default)
    {
        var expiry = DateTime.UtcNow.AddHours(-24);
        return await _repository.Where(p => p.Id == photoId && p.OwnerId == ownerId
                && p.BucketType == Configuration.BucketType.CheckIn && p.CheckInId == null && p.ShopAttachmentId == null
                && p.ShelfBagId == null && p.OwnerType != OwnerType.OwnershipEvidence && p.OwnershipClaimId == null
                && ((p.CollectionId == null && p.Status == PhotoStatus.Pending && p.UploadedAt >= expiry)
                    || (p.CollectionId == collectionId && (p.Status == PhotoStatus.Pending || p.Status == PhotoStatus.Confirmed))))
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.CollectionId, collectionId)
                .SetProperty(p => p.ClaimedAtUtc, DateTime.UtcNow), ct) == 1;
    }

    public Task<PhotoMetadata?> GetCollectionCoverAsync(Guid collectionId, Guid photoId, Guid ownerId, CancellationToken ct = default) =>
        _repository.AsNoTracking().FirstOrDefaultAsync(p => p.Id == photoId && p.CollectionId == collectionId
            && p.OwnerId == ownerId && p.BucketType == Configuration.BucketType.CheckIn
            && p.StorageKey.StartsWith("collection-covers/sealed/")
            && p.CollectionCoverValidatedAtUtc != null
            && (p.Status == PhotoStatus.Pending || p.Status == PhotoStatus.Confirmed), ct);
}
