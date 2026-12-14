namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record RevokeLoyaltyGrantCommand(Guid ActorId, Guid BusinessId, Guid GrantId, Guid RequestId, long ExpectedRevision);
