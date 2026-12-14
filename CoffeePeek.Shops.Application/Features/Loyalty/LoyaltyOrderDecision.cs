namespace CoffeePeek.Shops.Application.Features.Loyalty;

public sealed record LoyaltyOrderDecision(Guid ActorId, Guid RequestId, Guid OrderId, Guid? QuoteId, int QuoteRevision);
