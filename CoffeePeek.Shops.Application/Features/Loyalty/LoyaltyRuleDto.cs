using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record LoyaltyRuleDto(Guid RuleVersionId, int Number, int Threshold, Guid[] EligibleDrinkIds, Guid[] RewardDrinkIds, Guid[] PointIds, bool DiscountedAccrual, int RewardValidityDays,
    LoyaltyBenefitKind BenefitKind = LoyaltyBenefitKind.FreeDrink, int? DiscountPercent = null, int StampIntervalHours = LoyaltyGuestTerms.DefaultStampIntervalHours, bool PrintedQrStamps = true, int? StampValidityDays = null);
