using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record LoyaltyRuleInput(string Name, int Threshold, Guid[] EligibleDrinkIds, Guid[] RewardDrinkIds, Guid[] PointIds, bool DiscountedAccrual = false, int RewardValidityDays = 90);
