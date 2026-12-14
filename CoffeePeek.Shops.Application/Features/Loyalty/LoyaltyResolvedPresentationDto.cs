namespace CoffeePeek.Shops.Application.Features.Loyalty;

public sealed record LoyaltyResolvedPresentationDto(Guid MembershipId, Guid ProgramId, Guid PointId, string Purpose,
    int Progress, LoyaltyRuleDto Rule, LoyaltyRuleDto? NextRule, LoyaltyWalletCouponDto[] EligibleCoupons,
    bool CanAccrue, DateTime ServerTime, DateTime ExpiresAt)
{
    public LoyaltyRegisterDrinkDto[] RegisterDrinks { get; init; } = [];
}

public sealed record LoyaltyRegisterDrinkDto(Guid Id, string NameRu, string NameEn);
