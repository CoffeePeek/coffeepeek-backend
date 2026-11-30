namespace CoffeePeek.Shops.Application.Features.EditorialCollections;

public sealed record EditorialCollectionCoverAccess(Guid CollectionId, Guid PhotoId, string StorageKey,
    string ContentType, string Variant = "card");
