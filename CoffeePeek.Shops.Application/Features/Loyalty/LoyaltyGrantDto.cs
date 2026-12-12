namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record LoyaltyGrantDto(Guid BusinessId, Guid GrantId, Guid UserId, Guid[] PointIds, long Revision, bool IsActive);
