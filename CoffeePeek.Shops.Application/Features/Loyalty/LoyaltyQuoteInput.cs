namespace CoffeePeek.Shops.Application.Features.Loyalty;

/// <summary>One staff order. The server verifies any single benefit against the scanned presentation.</summary>
public sealed record LoyaltyQuoteInput(Guid ActorId, Guid RequestId, Guid ClientOrderId, string PresentationToken,
    Guid PointId, LoyaltyBasketLine[] Lines, Guid? EarnedRewardLineId, LoyaltyCouponSelection? ExistingCoupon = null)
{
    public override string ToString() => nameof(LoyaltyQuoteInput);
}
