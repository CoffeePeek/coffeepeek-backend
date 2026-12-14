namespace CoffeePeek.ShopsService.Controllers.Loyalty;

/// <summary>Accrual must omit couponId; Redeem must identify exactly one owned coupon.</summary>
public sealed record IssueLoyaltyPresentationRequest(Guid RequestId, Guid MembershipId, string Purpose, Guid? CouponId = null);
