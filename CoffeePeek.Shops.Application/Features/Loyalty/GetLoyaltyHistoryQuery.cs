namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record GetLoyaltyHistoryQuery(Guid ActorId, Guid MembershipId, string? Cursor = null, int Limit = 20);
