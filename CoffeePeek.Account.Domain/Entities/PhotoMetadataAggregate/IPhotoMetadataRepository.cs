namespace CoffeePeek.Account.Domain.Entities.PhotoMetadataAggregate;

public interface IPhotoMetadataRepository
{
    void Add(PhotoMetadata photoMetadata);
    Task<bool> ExistsForMediaPhotoAsync(Guid mediaPhotoId, CancellationToken ct);
}
