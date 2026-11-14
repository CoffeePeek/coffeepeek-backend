namespace CoffeePeek.Contract.Events;

/// <summary>Account committed a replacement of the owner's previous avatar.</summary>
public sealed record AvatarReplacedEvent(Guid OwnerId, Guid? OldMediaPhotoId, string OldStorageKey, Guid NewMediaPhotoId);
