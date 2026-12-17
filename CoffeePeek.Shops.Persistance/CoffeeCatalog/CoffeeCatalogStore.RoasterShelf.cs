using CoffeePeek.Contract.Dtos.PublicAddresses;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shops.Application.Features.CoffeeCatalog;
using Microsoft.EntityFrameworkCore;
using CoffeePeek.Shared.Kernel.Media;

namespace CoffeePeek.Shops.Persistance.CoffeeCatalog;

public sealed partial class CoffeeCatalogStore
{
    public async Task<RoasterCoffeeShelfPageDto?> RoasterShelfAsync(string slug, int offset, int limit,
        string? shelfVersion, CancellationToken ct)
    {
        if (offset < 0 || shelfVersion?.Length > 64 || offset > 0 && string.IsNullOrWhiteSpace(shelfVersion))
            throw new CoffeeCatalogException("Invalid shelf pagination; continuation requires shelfVersion.");
        limit = Math.Clamp(limit, 1, 36);
        var id = await ResolveRoasterAsync(slug, ct);
        if (id == Guid.Empty) return null;
        var options = shelfOptions?.Value ?? new RoasterCoffeeShelfOptions();
        var currency = options.PreferredCurrencies.GetValueOrDefault(id, options.DefaultCurrency);

        // One statement snapshot for membership, version, count and the page. The final LEFT JOIN
        // retains the summary even for an empty shelf or an offset beyond the final bag.
        var rows = await db.Database.SqlQuery<RoasterShelfQueryRow>($"""
            WITH eligible AS MATERIALIZED (
                SELECT p."Id", p."Name", p."Slug", p."Processing", p."CreatedAtUtc", p."UpdatedAtUtc"
                FROM "CoffeeProducts" p
                WHERE p."RoasterId" = {id} AND p."Status" = 'Published'
                  AND p."Slug" IS NOT NULL
                  AND EXISTS (
                      SELECT 1 FROM "CoffeeProductSources" s
                      JOIN "CoffeeVariants" v ON v."CoffeeProductSourceId" = s."Id"
                      WHERE s."CoffeeProductId" = p."Id" AND v."Availability" = 'InStock')
            ), summary AS (
                SELECT count(*)::int AS "Total",
                    md5('shelf-v1:' || {id}::text || coalesce(jsonb_agg(
                        jsonb_build_array("Id", "Name", "Slug")
                        ORDER BY lower("Name") COLLATE "C", "Id")::text, '[]')) AS "ShelfVersion",
                    max(greatest(coalesce(e."UpdatedAtUtc", e."CreatedAtUtc"), (
                        SELECT max(co."UpdatedAtUtc") FROM "CoffeeProductSources" s
                        JOIN "CoffeeProductPhotos" ph ON ph."CoffeeProductSourceId" = s."Id"
                        JOIN "CoffeePhotoCutouts" co ON co."MediaPhotoId" = ph."MediaPhotoId" AND co."SourceKey" = ph."StorageKey"
                        WHERE s."CoffeeProductId" = e."Id" AND co."RecipeVersion" = {CoffeeCutoutIdentity.RecipeVersion}
                    ))) AS "UpdatedAtUtc"
                FROM eligible e
            ), page AS (
                SELECT * FROM eligible
                ORDER BY lower("Name") COLLATE "C", "Id"
                OFFSET {offset} LIMIT {limit + 3}
            )
            SELECT summary.*, p."Id", p."Slug", p."Name",
                nullif(concat_ws(' · ', origin.names, nullif(p."Processing", '')), '') AS "Subtitle",
                photo."StorageKey", photo."CutoutKey", photo."CutoutWidth", photo."CutoutHeight", photo."CutoutUpdatedAtUtc",
                offer."Price", offer."Currency", offer."WeightGrams"
            FROM "Roasters" r CROSS JOIN summary LEFT JOIN page p ON true
            LEFT JOIN LATERAL (
                SELECT v."Price", v."Currency", v."WeightGrams"
                FROM "CoffeeProductSources" s JOIN "CoffeeVariants" v ON v."CoffeeProductSourceId" = s."Id"
                WHERE s."CoffeeProductId" = p."Id" AND v."Availability" = 'InStock'
                ORDER BY (v."Currency" = {currency}) DESC, v."Currency" COLLATE "C",
                    v."Price", v."WeightGrams" DESC NULLS LAST, v."Id"
                LIMIT 1
            ) offer ON true
            LEFT JOIN LATERAL (
                SELECT ph."StorageKey", co."StorageKey" AS "CutoutKey", co."Width" AS "CutoutWidth",
                    co."Height" AS "CutoutHeight", co."UpdatedAtUtc" AS "CutoutUpdatedAtUtc"
                FROM "CoffeeProductSources" s
                JOIN "CoffeeProductPhotos" ph ON ph."CoffeeProductSourceId" = s."Id"
                LEFT JOIN "CoffeePhotoCutouts" co ON co."MediaPhotoId" = ph."MediaPhotoId"
                    AND co."SourceKey" = ph."StorageKey" AND co."Status" = 'Ready'
                    AND co."RecipeVersion" = {CoffeeCutoutIdentity.RecipeVersion}
                WHERE s."CoffeeProductId" = p."Id"
                ORDER BY s."SourceKey" COLLATE "C", ph."SortIndex", ph."Id" LIMIT 1
            ) photo ON true
            LEFT JOIN LATERAL (
                SELECT string_agg(c."NameRu", ', ' ORDER BY c."NameRu" COLLATE "C") AS names
                FROM "CoffeeProductCountries" pc JOIN "Countries" c ON c."Code" = pc."CountryCode"
                WHERE pc."CoffeeProductId" = p."Id"
            ) origin ON true
            WHERE r."Id" = {id}
            ORDER BY lower(p."Name") COLLATE "C", p."Id"
            """).ToListAsync(ct);
        if (rows.Count == 0) return null;
        var summary = rows[0];
        if (shelfVersion is not null && !string.Equals(shelfVersion, summary.ShelfVersion, StringComparison.Ordinal))
            throw new CoffeeShelfChangedException();
        var bags = rows.Where(r => r.Id.HasValue).Select(r => new RoasterShelfBagDto(r.Id!.Value,
            r.Slug!, $"/coffees/{r.Slug}", r.Name!,
            new(r.CutoutKey is null ? "card" : "cutout",
                MediaStorageUrlBuilder.BuildPublicUrl(media.Value.PublicEndpoint, media.Value.ShopBucketName, r.CutoutKey),
                MediaStorageUrlBuilder.BuildPublicUrl(media.Value.PublicEndpoint, media.Value.ShopBucketName, r.StorageKey),
                r.CutoutWidth.HasValue && r.CutoutHeight > 0 ? r.CutoutWidth.Value / (double)r.CutoutHeight.Value : null),
            r.Subtitle, r.Price!.Value, r.Currency!, r.WeightGrams)).ToArray();
        return new(bags.Take(limit).ToArray(), bags.Skip(limit).ToArray(), summary.Total, offset, limit,
            (long)offset + limit < summary.Total, summary.ShelfVersion, summary.UpdatedAtUtc);
    }
}
