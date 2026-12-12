namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record GetOwnerLoyaltyProgramsQuery(Guid ActorId, Guid BusinessId, string? Cursor = null, int Limit = 20);
