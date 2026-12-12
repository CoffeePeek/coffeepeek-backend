using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record LoyaltyWalletCouponDto(Guid CouponId, Guid MembershipId, string Source, Guid? CampaignId, Guid[] DrinkIds, decimal? DiscountPercent, DateTime ExpiresAtUtc, string Status, bool CanPresent);
