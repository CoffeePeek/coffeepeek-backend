namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record CreateLoyaltyBusinessCommand(Guid ActorId, Guid RequestId, string Title, Guid[] ShopIds);
