using CoffeePeek.Contract.Dtos.Discovery;
using CoffeePeek.Shared.Domain.PublicAddresses;
using CoffeePeek.Shared.Kernel.Options;
using CoffeePeek.Shops.Application.Features.Discovery;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.DiscoveryAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CoffeePeek.Shops.Persistance.Discovery;

public sealed class WantToTryStore(ShopsDbContext db, IOptions<MediaPublicUrlOptions>? media = null) : IWantToTryStore
{
    private const string Kind = "coffee_shop";

    public async Task<DiscoveryFavoriteItem[]> ListAsync(Guid userId, CancellationToken ct)
    {
        var rows = await db.WantToTryShops.AsNoTracking().Where(w => w.UserId == userId)
            .OrderByDescending(w => w.CreatedAtUtc).ThenBy(w => w.ShopId).ToArrayAsync(ct);
        // The favorite is only the card reader's input here; nothing is written to the favorites tables.
        return await DiscoveryFavoriteCards.ReadAsync(db,
            rows.Select(w => new DiscoveryFavorite(w.UserId, Kind, w.ShopId, w.CreatedAtUtc)).ToArray(), media, ct);
    }

    public Task<int> CountAsync(Guid userId, CancellationToken ct) =>
        (from w in db.WantToTryShops
         join s in db.Shops on w.ShopId equals s.Id
         where w.UserId == userId && s.Status == CoffeeShopStatus.Active && !s.IsHidden && s.PublicSlug != null
         select w).CountAsync(ct);

    public async Task SetAsync(Guid userId, string slug, bool wanted, CancellationToken ct)
    {
        if (!PublicSlug.IsValid(slug)) throw new DiscoveryException("Invalid public slug.");
        var shopId = await PlaceSlugs.FindAsync(db, Kind, slug, ct);
        // Only adding needs a visible shop: a mark on a hidden one must stay removable, or it returns with the shop.
        var allowed = shopId != Guid.Empty && (!wanted ||
            await db.Shops.AnyAsync(s => s.Id == shopId && s.Status == CoffeeShopStatus.Active && !s.IsHidden, ct));
        if (!allowed) throw new DiscoveryException("Coffee shop not found.", 404, "NOT_FOUND");

        await using var ownedTransaction = db.Database.IsNpgsql() && db.Database.CurrentTransaction == null
            ? await db.Database.BeginTransactionAsync(ct) : null;
        // The owner's lock makes repeated and parallel requests idempotent and rejects a deleted account.
        await SavedCollectionDefault.LockAsync(db, userId, ct);
        var row = await db.WantToTryShops.FindAsync([userId, shopId], ct);
        if (wanted && row is null) db.WantToTryShops.Add(new WantToTryShop(userId, shopId));
        if (!wanted && row is not null) db.WantToTryShops.Remove(row);
        await db.SaveChangesAsync(ct);
        if (ownedTransaction != null) await ownedTransaction.CommitAsync(ct);
    }

    public Task RemoveVisitedAsync(Guid userId, Guid shopId, DateTime checkedInAtUtc, CancellationToken ct) =>
        db.WantToTryShops.Where(w => w.UserId == userId && w.ShopId == shopId && w.CreatedAtUtc <= checkedInAtUtc).ExecuteDeleteAsync(ct);

    public async Task DeleteForOwnerAsync(Guid owner, CancellationToken ct)
    {
        await SavedCollectionDefault.LockForAccountDeletionAsync(db, owner, ct);
        db.WantToTryShops.RemoveRange(await db.WantToTryShops.Where(w => w.UserId == owner).ToArrayAsync(ct));
        await db.SaveChangesAsync(ct);
    }
}
