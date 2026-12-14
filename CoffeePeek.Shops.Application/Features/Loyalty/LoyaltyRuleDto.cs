using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record LoyaltyRuleDto(Guid RuleVersionId, int Number, int Threshold, Guid[] EligibleDrinkIds, Guid[] RewardDrinkIds, Guid[] PointIds, bool DiscountedAccrual, int RewardValidityDays);
