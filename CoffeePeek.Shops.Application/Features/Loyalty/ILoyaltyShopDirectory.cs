namespace CoffeePeek.Shops.Application.Features.Loyalty;
public interface ILoyaltyShopDirectory
{
    Task<Guid?> ResolveSlugAsync(string slug, CancellationToken ct);
    Task<LoyaltyShopPublicInfo[]> ReadPublicAsync(Guid[] shopIds, CancellationToken ct);
}
