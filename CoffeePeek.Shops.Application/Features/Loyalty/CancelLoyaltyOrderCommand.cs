namespace CoffeePeek.Shops.Application.Features.Loyalty;

public sealed record CancelLoyaltyOrderCommand(Guid ActorId, Guid RequestId, Guid OrderId, int QuoteRevision);
