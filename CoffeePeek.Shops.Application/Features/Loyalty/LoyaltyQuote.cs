namespace CoffeePeek.Shops.Application.Features.Loyalty;

public sealed record LoyaltyQuote(Guid OrderId, Guid QuoteId, int QuoteRevision, Guid PointId,
    DateTime CreatedAt, DateTime ExpiresAt, DateTime ServerTime, LoyaltyRuleDto[] RuleSnapshots, LoyaltyAccrualPlan Plan,
    LoyaltyCouponSelection? ExistingCoupon = null);
