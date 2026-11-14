namespace CoffeePeek.Contract.Dtos.Avatars;

/// <summary>Metadata of a verified avatar stored under its permanent Media key.</summary>
public sealed record ConfirmedAvatarDto(Guid PhotoId, string StorageKey, string FileName, string ContentType, long SizeBytes);
