namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record PauseLoyaltyProgramCommand(Guid ActorId, Guid BusinessId, Guid ProgramId, Guid RequestId, long ExpectedRevision, bool Pause);
