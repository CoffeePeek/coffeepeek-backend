namespace CoffeePeek.Shops.Application.Features.Loyalty;

public sealed record LoyaltyCardAfterDto(Guid RuleVersionId, int Progress, int Threshold);
