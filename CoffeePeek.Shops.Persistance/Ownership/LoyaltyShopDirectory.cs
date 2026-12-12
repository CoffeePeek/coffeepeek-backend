using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;
namespace CoffeePeek.Shops.Persistance.Ownership;
public sealed class LoyaltyShopDirectory(ShopsDbContext db) : ILoyaltyShopDirectory
{
    public Task<Guid?> ResolveSlugAsync(string slug, CancellationToken ct) => db.Shops.AsNoTracking()
        .Where(x => x.PublicSlug == slug && !x.IsHidden).Select(x => (Guid?)x.Id).SingleOrDefaultAsync(ct);
    public Task<LoyaltyShopPublicInfo[]> ReadPublicAsync(Guid[] shopIds, CancellationToken ct) => db.Shops.AsNoTracking()
        .Where(x => shopIds.Contains(x.Id) && !x.IsHidden).Select(x => new LoyaltyShopPublicInfo(x.Id, x.Name, x.PublicSlug)).ToArrayAsync(ct);
}
