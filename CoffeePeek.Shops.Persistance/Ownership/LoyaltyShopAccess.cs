using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.OwnershipAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;
namespace CoffeePeek.Shops.Persistance.Ownership;

public sealed class LoyaltyShopAccess(ShopsDbContext db) : ILoyaltyShopAccess
{
    public async Task<LoyaltyShopBinding[]> ReadAsync(Guid owner, Guid[] shopIds, bool lockForWrite, CancellationToken ct)
    {
        if (lockForWrite)
        {
            if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("An existing transaction is required.");
            // Stable lock order. SHARE conflicts with owner/profile UPDATE, but does not mutate Shops.
            await db.Shops.FromSqlInterpolated($"SELECT * FROM \"Shops\" WHERE \"Id\" = ANY({shopIds}) ORDER BY \"Id\" FOR SHARE")
                .AsNoTracking().ToArrayAsync(ct);
        }
        return await db.Shops.AsNoTracking().Where(s => shopIds.Contains(s.Id) && s.OwnerUserId == owner && !s.IsHidden)
            .Select(s => new LoyaltyShopBinding(s.Id, db.Set<BusinessOwnershipChange>().LongCount(c =>
                c.BusinessType == BusinessType.CoffeeShop && c.BusinessId == s.Id), s.Name)).ToArrayAsync(ct);
    }

    public Task<LoyaltyShopOwner[]> ReadOwnersAsync(Guid[] shopIds, CancellationToken ct) =>
        db.Shops.AsNoTracking().Where(s => shopIds.Contains(s.Id) && s.OwnerUserId != null && !s.IsHidden)
            .Select(s => new LoyaltyShopOwner(s.Id, s.OwnerUserId!.Value, db.Set<BusinessOwnershipChange>().LongCount(c =>
                c.BusinessType == BusinessType.CoffeeShop && c.BusinessId == s.Id))).ToArrayAsync(ct);
}
