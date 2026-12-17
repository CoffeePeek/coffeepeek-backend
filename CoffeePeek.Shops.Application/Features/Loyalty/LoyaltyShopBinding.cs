namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record LoyaltyShopBinding(Guid ShopId, long OwnershipRevision, string? DisplayName = null);
