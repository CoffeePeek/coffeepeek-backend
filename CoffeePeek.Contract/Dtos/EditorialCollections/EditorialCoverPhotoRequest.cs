#nullable enable
namespace CoffeePeek.Contract.Dtos.EditorialCollections;

public sealed record EditorialCoverPhotoRequest(string FileName, string ContentType, long SizeBytes,
    EditorialCoverCrop? Crop = null, Guid RequestId = default);
