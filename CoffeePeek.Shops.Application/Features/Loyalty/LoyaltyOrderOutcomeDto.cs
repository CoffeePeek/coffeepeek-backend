namespace CoffeePeek.Shops.Application.Features.Loyalty;

public sealed record LoyaltyOrderOutcomeDto(Guid OrderId, string State, DateTime ServerTime, DateTime ExpiresAt,
    Guid[] LedgerOperationIds, LoyaltyCardAfterDto? CardAfter, Guid[] IssuedCoupons, Guid? RedeemedCouponId,
    Guid? ReviewId, string? SafeErrorCode);
