namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>Opaque worker ownership; a new token fences every reclaimed lease.</summary>
public sealed record AttributionOutboxLease(Guid Token, Guid RequestId);
