namespace CoffeePeek.Shops.Application.Features.Loyalty;

public sealed record GetLoyaltyOrderQuery(Guid ActorId, Guid OrderId, bool Work);
