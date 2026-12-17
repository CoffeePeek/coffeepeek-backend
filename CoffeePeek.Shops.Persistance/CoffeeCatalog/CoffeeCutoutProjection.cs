using CoffeePeek.Contract.Events.Photo;
using CoffeePeek.Shops.Application.Features.CoffeeCatalog;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.CoffeeCatalog;

public sealed class CoffeeCutoutProjection(ShopsDbContext db) : ICoffeeCutoutProjection
{
    public async Task ApplyAsync(CoffeeCutoutCompletedEvent message, CancellationToken ct)
    {
        if (!message.IsValid()) throw new ArgumentException("Invalid coffee cutout event.");
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "CoffeePhotoCutouts" ("MediaPhotoId", "RecipeVersion", "JobId", "SourceKey", "Status",
                "StorageKey", "Width", "Height", "QualityScore", "FailureCode", "UpdatedAtUtc")
            VALUES ({message.MediaPhotoId}, {message.RecipeVersion}, {message.JobId}, {message.SourceKey}, {message.Status},
                {message.StorageKey}, {message.Width}, {message.Height}, {message.QualityScore}, {message.FailureCode}, {message.UpdatedAtUtc})
            ON CONFLICT ("MediaPhotoId", "RecipeVersion") DO UPDATE SET
                "JobId" = EXCLUDED."JobId", "Status" = EXCLUDED."Status", "StorageKey" = EXCLUDED."StorageKey",
                "Width" = EXCLUDED."Width", "Height" = EXCLUDED."Height", "QualityScore" = EXCLUDED."QualityScore",
                "FailureCode" = EXCLUDED."FailureCode", "UpdatedAtUtc" = EXCLUDED."UpdatedAtUtc"
            WHERE "CoffeePhotoCutouts"."SourceKey" = EXCLUDED."SourceKey"
                AND "CoffeePhotoCutouts"."UpdatedAtUtc" < EXCLUDED."UpdatedAtUtc"
            """, ct);
    }
}
