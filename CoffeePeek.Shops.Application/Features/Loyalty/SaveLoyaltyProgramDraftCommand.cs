namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record SaveLoyaltyProgramDraftCommand(Guid ActorId, Guid BusinessId, Guid ProgramId, Guid RequestId, long ExpectedRevision, LoyaltyRuleInput Rules);
