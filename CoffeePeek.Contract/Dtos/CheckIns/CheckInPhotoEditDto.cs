#nullable enable

namespace CoffeePeek.Contract.Dtos.CheckIns;

/// <summary>One gallery position: keep an existing photo by ID, or claim a new upload by storage key.</summary>
public sealed record CheckInPhotoEditDto(Guid? PhotoId = null, string? StorageKey = null);
