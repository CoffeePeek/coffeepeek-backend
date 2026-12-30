using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record LoyaltyRuleInput(string Name, int Threshold, Guid[] EligibleDrinkIds, Guid[] RewardDrinkIds, Guid[] PointIds, bool DiscountedAccrual = false, int RewardValidityDays = 90,
    LoyaltyBenefitKind BenefitKind = LoyaltyBenefitKind.FreeDrink, int? DiscountPercent = null, int StampIntervalHours = LoyaltyGuestTerms.DefaultStampIntervalHours, bool PrintedQrStamps = true, int? StampValidityDays = null);
