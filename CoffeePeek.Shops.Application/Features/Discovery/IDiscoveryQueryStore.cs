using CoffeePeek.Contract.Dtos.Discovery;
using CoffeePeek.Shops.Application.Features.CoffeeShop.GetShopsInBounds;

namespace CoffeePeek.Shops.Application.Features.Discovery;

public interface IDiscoveryQueryStore
{
    Task<GetShopsInBoundsResponse> MapShopsAsync(CoffeeShopMapRequest request, Guid? userId, CancellationToken ct);
    Task<CoffeeShopPage> SearchShopsAsync(CoffeeShopSearchRequest request, Guid? userId, CancellationToken ct);
    /// <summary>Shops of the same city that share the most with this one; null when the shop is not public.</summary>
    Task<SimilarCoffeeShops?> SimilarShopsAsync(string slug, Guid? userId, CancellationToken ct);
    Task<CoffeePage> SearchCoffeesAsync(CoffeeSearchRequest request, CancellationToken ct);
    Task<CoffeeFacetsResult> CoffeeFacetsAsync(CoffeeFacetsRequest request, CancellationToken ct);
    Task<PublicShopCoffeeShelf?> ShopCoffeeShelfAsync(string slug, CancellationToken ct);
    Task<CoffeeDetails?> CoffeeDetailsAsync(string slug, CancellationToken ct);
}
