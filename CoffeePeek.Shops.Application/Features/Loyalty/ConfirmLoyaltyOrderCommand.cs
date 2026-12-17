namespace CoffeePeek.Shops.Application.Features.Loyalty;

public sealed record ConfirmLoyaltyOrderCommand(Guid ActorId, Guid RequestId, Guid OrderId, Guid QuoteId, int QuoteRevision, bool PaymentConfirmed);
