namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record GetOwnerLoyaltyProgramQuery(Guid ActorId, Guid BusinessId, Guid ProgramId);
