using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record LoyaltyPublicCampaignDto(Guid CampaignId, string Name, LoyaltyCampaignKind Kind, decimal? DiscountPercent, Guid[] DrinkIds, Guid[] PointIds, DateTime ExpiresAtUtc);
