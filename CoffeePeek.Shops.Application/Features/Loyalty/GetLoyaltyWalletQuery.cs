namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record GetLoyaltyWalletQuery(Guid ActorId, string? Cursor = null, int Limit = 20);
