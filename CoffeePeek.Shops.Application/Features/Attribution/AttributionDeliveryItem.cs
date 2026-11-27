namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>Private dispatcher projection. Never log its payload or use identities as metric labels.</summary>
public sealed record AttributionDeliveryItem(Guid Id, Guid? UserId, Guid? ObserverUserId, Guid? ObserverId,
    bool ObserverValid, string Event, string PermissionBasis, string PermissionRevision, string PayloadJson,
    DateTimeOffset OccurredAtUtc, DateTimeOffset CreatedAtUtc, int Attempts);
