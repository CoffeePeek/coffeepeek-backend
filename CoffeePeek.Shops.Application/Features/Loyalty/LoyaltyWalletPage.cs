using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record LoyaltyWalletPage(LoyaltyCardDto[] Cards, LoyaltyWalletCouponDto[] Coupons, string? NextCursor, DateTime ServerTime);
