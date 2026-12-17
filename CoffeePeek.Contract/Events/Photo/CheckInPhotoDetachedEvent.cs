namespace CoffeePeek.Contract.Events;

/// <summary>Shops removed one photo from a live check-in gallery or hid its bag card; Media removes its bytes.</summary>
public sealed record CheckInPhotoDetachedEvent(Guid UserId, Guid CheckInId, Guid PhotoId, DateTime DetachedAtUtc);
