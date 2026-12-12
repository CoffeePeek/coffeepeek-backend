namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record InviteLoyaltyStaffCommand(Guid ActorId, Guid BusinessId, Guid RequestId, Guid RecipientUserId, Guid[] PointIds, DateTime ExpiresAtUtc);
