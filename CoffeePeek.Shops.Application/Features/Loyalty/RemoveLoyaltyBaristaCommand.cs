namespace CoffeePeek.Shops.Application.Features.Loyalty;

public sealed record RemoveLoyaltyBaristaCommand(Guid ActorId, Guid ShopId, Guid BaristaId);
