namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record JoinLoyaltyProgramCommand(Guid ActorId, Guid ProgramId, Guid RequestId);
