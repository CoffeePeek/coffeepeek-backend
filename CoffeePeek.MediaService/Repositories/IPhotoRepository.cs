using CoffeePeek.MediaService.Data;
using CoffeePeek.Contract.Dtos.ShopPhotos;

namespace CoffeePeek.MediaService.Repositories;

public interface IPhotoRepository
{
    Task<bool> TryClaimCollectionCoverAsync(Guid photoId, Guid ownerId, Guid collectionId, CancellationToken ct = default);
    Task<PhotoMetadata?> GetCollectionCoverAsync(Guid collectionId, Guid photoId, Guid ownerId, CancellationToken ct = default);
    void Add(PhotoMetadata metadata);
    void AddRange(IEnumerable<PhotoMetadata> photoMetadatas);
    void AddEvidenceBinding(Guid photoId, Guid claimId);
    Task<bool> HasEvidenceBindingAsync(Guid photoId, Guid claimId, CancellationToken ct = default);
    Task<PhotoMetadata?> GetByIdAsync(Guid commandPhotoId, CancellationToken ct = default);

    Task<List<PhotoMetadata>> GetByStorageKeysAsync(
        Guid ownerId,
        IReadOnlyCollection<string> storageKeys,
        CancellationToken ct = default);

    Task<bool> TryClaimAsync(Guid photoId, Guid ownerId, Guid checkInId, CancellationToken ct = default);
    Task<bool> TryClaimShopBatchAsync(IReadOnlyList<Guid> photoIds, Guid ownerId, Guid shopId,
        ShopPhotoAttachmentKind kind, CancellationToken ct = default);
    Task<IAsyncDisposable> AcquireClaimLocksAsync(Guid ownerId, IReadOnlyCollection<string> storageKeys, CancellationToken ct = default);
    Task LockPhotoForTransactionAsync(Guid photoId, CancellationToken ct);
    Task<List<PhotoMetadata>> GetClaimPhotosAsync(Guid ownerId, IReadOnlyCollection<string> storageKeys, CancellationToken ct = default);
    Task ReleaseClaimAsync(Guid ownerId, Guid checkInId, CancellationToken ct = default);
    Task<PhotoMetadata?> GetCheckInPhotoAsync(Guid checkInId, Guid photoId, Guid ownerId, CancellationToken ct = default);
    Task<bool> TryClaimShelfBagAsync(Guid photoId, Guid ownerId, Guid bagId, CancellationToken ct = default);
    Task<PhotoMetadata?> GetShelfBagPhotoAsync(Guid bagId, Guid photoId, Guid ownerId, CancellationToken ct = default);
}
