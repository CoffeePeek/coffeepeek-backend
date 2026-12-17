#nullable enable
namespace CoffeePeek.Contract.Dtos.EditorialCollections;

public sealed record EditorialCoverUpload(string StorageKey, Guid? PhotoId = null, string? ContentType = null,
    long? SizeBytes = null, string? FileName = null);
