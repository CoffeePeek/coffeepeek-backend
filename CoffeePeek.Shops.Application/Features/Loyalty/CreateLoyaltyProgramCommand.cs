namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record CreateLoyaltyProgramCommand(Guid ActorId, Guid BusinessId, Guid RequestId, LoyaltyRuleInput Rules);
