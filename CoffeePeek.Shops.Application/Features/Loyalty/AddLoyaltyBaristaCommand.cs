namespace CoffeePeek.Shops.Application.Features.Loyalty;

public sealed record AddLoyaltyBaristaCommand(Guid ActorId, Guid ShopId, string UserName);
