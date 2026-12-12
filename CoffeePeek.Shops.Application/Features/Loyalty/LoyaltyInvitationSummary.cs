namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record LoyaltyInvitationSummary(Guid InvitationId, Guid RecipientUserId, Guid[] PointIds, DateTime ExpiresAtUtc, DateTime? AcceptedAtUtc, DateTime? CancelledAtUtc);
