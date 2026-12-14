namespace CoffeePeek.Shops.Application.Features.Loyalty;

public sealed record LoyaltyResolvedPresentationDto(Guid MembershipId, Guid ProgramId, Guid PointId, string Purpose,
    int Progress, LoyaltyRuleDto Rule, LoyaltyRuleDto? NextRule, LoyaltyWalletCouponDto[] EligibleCoupons,
    bool CanAccrue, DateTime ServerTime, DateTime ExpiresAt);
