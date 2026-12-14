namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record GetOwnerLoyaltyBusinessesQuery(Guid ActorId, string? Cursor = null, int Limit = 20);
