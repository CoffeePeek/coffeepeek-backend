using CoffeePeek.Contract.Dtos.Discovery;

namespace CoffeePeek.Shops.Application.Features.Discovery;

public interface IWantToTryStore
{
    Task<DiscoveryFavoriteItem[]> ListAsync(Guid userId, CancellationToken ct);
    /// <summary>Counts the same available shops that <see cref="ListAsync"/> returns.</summary>
    Task<int> CountAsync(Guid userId, CancellationToken ct);
    Task SetAsync(Guid userId, string slug, bool wanted, CancellationToken ct);
    /// <summary>Removes the shop unless it was added again after the check-in.</summary>
    Task RemoveVisitedAsync(Guid userId, Guid shopId, DateTime checkedInAtUtc, CancellationToken ct);
    Task DeleteForOwnerAsync(Guid owner, CancellationToken ct);
}
