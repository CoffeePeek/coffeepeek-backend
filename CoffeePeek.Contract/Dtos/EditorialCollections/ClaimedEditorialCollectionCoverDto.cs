namespace CoffeePeek.Contract.Dtos.EditorialCollections;

public sealed record ClaimedEditorialCollectionCoverDto(Guid PhotoId, string StorageKey, string ContentType, long SizeBytes);
