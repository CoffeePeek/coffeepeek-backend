namespace CoffeePeek.Shops.Application.Features.Loyalty;

public sealed record LoyaltyAccrualPlan(int StampsBefore, LoyaltyAccrualLine[] NormalizedLines,
    LoyaltyCardAfterDto CardAfter, Dictionary<int, Guid> RewardRulesByCycle, int? AppliedCycle);
