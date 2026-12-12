namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record LoyaltyInvitationDto(Guid BusinessId, Guid InvitationId, Guid RecipientUserId, Guid[] PointIds, DateTime ExpiresAtUtc, string? OneTimeToken);
