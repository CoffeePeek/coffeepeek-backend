using CoffeePeek.Contract.Dtos.Coffee;
using CoffeePeek.Shops.Application.Features.CoffeeCatalog;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.CoffeeCatalog;

public sealed class CoffeeCutoutCandidates(ShopsDbContext db) : ICoffeeCutoutCandidates
{
    public async Task<CoffeeCutoutCandidate[]> ReadAsync(Guid? afterPhotoId, int limit, CancellationToken ct)
    {
        if (limit is < 1 or > 100) throw new ArgumentException("Invalid coffee cutout batch size.");
        // A shared original is returned once, along with distinct referring products. No writes in inventory.
        var rows = await db.Database.SqlQuery<CoffeeCutoutCandidateRow>($"""
            SELECT ph."MediaPhotoId", ph."StorageKey" AS "SourceKey", array_agg(DISTINCT p."Id") AS "ProductIds"
            FROM "CoffeeProducts" p JOIN "CoffeeProductSources" s ON s."CoffeeProductId" = p."Id"
            JOIN "CoffeeProductPhotos" ph ON ph."CoffeeProductSourceId" = s."Id"
            WHERE p."Status" = 'Published' AND p."Slug" IS NOT NULL
              AND ({afterPhotoId}::uuid IS NULL OR ph."MediaPhotoId" > {afterPhotoId})
              AND EXISTS (SELECT 1 FROM "CoffeeProductSources" avs JOIN "CoffeeVariants" v ON v."CoffeeProductSourceId" = avs."Id"
                  WHERE avs."CoffeeProductId" = p."Id" AND v."Availability" = 'InStock')
            GROUP BY ph."MediaPhotoId", ph."StorageKey" ORDER BY ph."MediaPhotoId" LIMIT {limit}
            """).ToArrayAsync(ct);
        return rows.Select(r => new CoffeeCutoutCandidate(r.MediaPhotoId, r.SourceKey, r.ProductIds)).ToArray();
    }
}
