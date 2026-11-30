namespace CoffeePeek.MediaService.Services;

public interface IEditorialCoverReferenceLookup
{
    Task<bool?> IsReferencedAsync(Guid collectionId, Guid photoId, CancellationToken ct);
}
