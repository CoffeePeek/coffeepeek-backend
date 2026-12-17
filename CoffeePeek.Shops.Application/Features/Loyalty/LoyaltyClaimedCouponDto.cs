using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;

namespace CoffeePeek.Shops.Application.Features.Loyalty;

/// <summary>Immutable grant receipt. Current availability is read from the wallet, not inferred on replay.</summary>
public sealed record LoyaltyClaimedCouponDto(Guid CouponId, Guid MembershipId, Guid CampaignId,
    string Name, LoyaltyCampaignKind Kind, decimal? DiscountPercent, Guid[] DrinkIds, Guid[] PointIds,
    DateTime ServerTime, DateTime ExpiresAt);
