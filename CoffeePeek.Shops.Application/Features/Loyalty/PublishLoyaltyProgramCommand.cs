namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record PublishLoyaltyProgramCommand(Guid ActorId, Guid BusinessId, Guid ProgramId, Guid RequestId, long ExpectedRevision);
