namespace CoffeePeek.Shops.Application.Features.Loyalty;
/// <summary>Shops-owned read adapter; never exposes tracked shop entities.</summary>
public interface ILoyaltyShopAccess
{
    Task<LoyaltyShopBinding[]> ReadAsync(Guid owner, Guid[] shopIds, bool lockForWrite, CancellationToken ct);
    /// <summary>Current owners of visible shops, for reads that cover many businesses at once.</summary>
    Task<LoyaltyShopOwner[]> ReadOwnersAsync(Guid[] shopIds, CancellationToken ct);
}
