namespace CoffeePeek.Shops.Application.Features.Loyalty;

/// <summary>Internal accrual subset of the shared quote input. No coupon redemption or client balances.</summary>
public sealed record LoyaltyQuoteInput(Guid ActorId, Guid RequestId, Guid ClientOrderId, string PresentationToken,
    Guid PointId, LoyaltyBasketLine[] Lines, Guid? EarnedRewardLineId)
{
    public override string ToString() => nameof(LoyaltyQuoteInput);
}
