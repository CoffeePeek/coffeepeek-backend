namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record LoyaltyWorkPoint(Guid BusinessId, Guid PointId, Guid ShopId, string Role, Guid? GrantId, long AccessRevision, string[] Capabilities, string? DisplayName = null);
