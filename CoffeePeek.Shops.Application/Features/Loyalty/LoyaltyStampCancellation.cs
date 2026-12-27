namespace CoffeePeek.Shops.Application.Features.Loyalty;

public sealed record LoyaltyStampCancellation(DateTime CancelledAtUtc, string Reason);
