namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>Transport context extracted by the trusted HTTP adapter.</summary>
public sealed record AttributionCall(Guid? UserId, Guid IdempotencyKey, string? ObserverToken = null);
