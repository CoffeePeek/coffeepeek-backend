namespace CoffeePeek.Shops.Application.Features.EditorialCollections;

public interface IEditorialCollectionCoverStore
{
    Task<EditorialCollectionCover> ClaimAsync(Guid actorId, Guid collectionId, string storageKey, CancellationToken ct);
    Task<HttpResponseMessage> DownloadAsync(EditorialCollectionCoverAccess access, CancellationToken ct);
}
