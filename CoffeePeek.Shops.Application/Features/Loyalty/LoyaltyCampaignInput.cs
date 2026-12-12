using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record LoyaltyCampaignInput(string Name, LoyaltyCampaignKind Kind, decimal? DiscountPercent, Guid[] DrinkIds, Guid[] PointIds, int Limit, DateTime ExpiresAtUtc);
