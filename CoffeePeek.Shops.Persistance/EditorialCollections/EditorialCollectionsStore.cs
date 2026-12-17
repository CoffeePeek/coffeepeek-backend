using CoffeePeek.Shared.Kernel.Options;
using CoffeePeek.Shops.Application.Features.EditorialCollections;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.EditorialCollectionAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Wolverine;

namespace CoffeePeek.Shops.Persistance.EditorialCollections;

/// <summary>Discovery-owned editorial documents; staff IDs grant no ownership of content or media.</summary>
public sealed partial class EditorialCollectionsStore(ShopsDbContext db, IEditorialCollectionCoverStore covers,
    IMessageBus bus, IOptions<MediaPublicUrlOptions>? media = null) : IEditorialCollectionsStore
{
    private IQueryable<CoffeeShop> AvailableShops() => db.Shops.AsNoTracking().Where(s =>
        !s.IsHidden && s.PublicSlug != null && s.Status == CoffeeShopStatus.Active);

    private async Task<EditorialCollection> RequiredAsync(Guid id, CancellationToken ct) =>
        await db.EditorialCollections.SingleOrDefaultAsync(c => c.Id == id, ct)
        ?? throw new EditorialCollectionException("Collection not found.", 404, "NOT_FOUND");

    private Task<EditorialCollectionRevision> RevisionAsync(Guid id, CancellationToken ct) =>
        db.EditorialCollectionRevisions.AsNoTracking().Include(r => r.Items).SingleAsync(r => r.Id == id, ct);

    private static void EnsureRevision(EditorialCollection row, long expected)
    {
        if (expected < 1 || row.Revision != expected)
            throw new EditorialCollectionException("Collection changed; reload before saving.", 409, "REVISION_CONFLICT", row.Revision);
    }

    private static void PageSize(int value, int max = 50)
    {
        if (value < 1 || value > max) throw new EditorialCollectionException("Invalid page size.", 400, "INVALID_PAGE");
    }

    private static void Locale(string locale)
    {
        if (locale is not ("ru" or "be")) throw new EditorialCollectionException("Unknown locale.", 400, "INVALID_LOCALE");
    }
}
