namespace CoffeePeek.Shops.Application.Features.Loyalty;

public sealed record CancelLoyaltyStampCommand(Guid ActorId, Guid ShopId, Guid VisitId, string Reason);
