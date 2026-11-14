namespace CoffeePeek.Contract.Dtos.Avatars;

/// <summary>The upload key issued by Media for the authenticated account.</summary>
public sealed record ConfirmAvatarUploadRequest(string StorageKey);
