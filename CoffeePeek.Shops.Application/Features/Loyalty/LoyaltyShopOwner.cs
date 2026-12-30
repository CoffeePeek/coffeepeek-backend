namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record LoyaltyShopOwner(Guid ShopId, Guid OwnerUserId, long OwnershipRevision);
