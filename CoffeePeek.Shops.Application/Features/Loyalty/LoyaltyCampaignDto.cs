using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record LoyaltyCampaignDto(Guid BusinessId, Guid CampaignId, Guid ProgramId, string Name, LoyaltyCampaignKind Kind, decimal? DiscountPercent, Guid[] DrinkIds, Guid[] PointIds, int Limit, int IssuedCount, DateTime ExpiresAtUtc, bool Published, bool Stopped, long Revision);
