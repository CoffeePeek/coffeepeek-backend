namespace CoffeePeek.Shops.Application.Features.Loyalty;

public sealed record LoyaltyWorkInvitationDto(Guid InvitationId, Guid ShopId, string ShopName, DateTime ExpiresAtUtc);
