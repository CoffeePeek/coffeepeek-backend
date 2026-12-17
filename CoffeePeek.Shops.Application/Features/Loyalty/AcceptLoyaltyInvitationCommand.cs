namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record AcceptLoyaltyInvitationCommand(Guid ActorId, Guid BusinessId, Guid InvitationId, Guid RequestId, string OneTimeToken);
