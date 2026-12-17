using System.Text.Json.Nodes;
using CoffeePeek.MediaService.Configuration;
using CoffeePeek.MediaService.Data;
using CoffeePeek.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace CoffeePeek.MediaService.Tests;

[Trait("Category", LivePostgresServer.Category)]
public sealed class EditorialCoverMigrationLiveTests
{
    private const string Previous = "20261103134700_AddCollectionCovers";
    private const string Migration = "20261130225549_AddEditorialCollectionCovers";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UpgradePreservesPersonalCoverAndRollbackRefusesToDiscardEditorialOwnership()
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        var connection = await LivePostgresServer.CreateDatabaseAsync("editorialmedia", Ct);
        try
        {
            await using var db = new MediaDbContext(new DbContextOptionsBuilder<MediaDbContext>().UseNpgsql(connection).Options);
            await db.GetService<IMigrator>().MigrateAsync(Previous, Ct);
            var oldId = Guid.NewGuid();
            var owner = Guid.NewGuid();
            var collection = Guid.NewGuid();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Photos" ("Id","FileName","ContentType","StorageKey","SizeBytes","UploadedAt","Status","BucketType","OwnerType","OwnerId","CollectionId","CollectionCoverValidatedAtUtc")
                VALUES ({oldId},'old.jpg','image/jpeg','collection-covers/sealed/old.jpg',100,{DateTime.UtcNow},'Confirmed','CheckIn','Shop',{owner},{collection},{DateTime.UtcNow})
                """, Ct);
            var before = await HistoricalAsync(db, oldId);
            await db.Database.MigrateAsync(Ct);
            Assert.False(db.Database.HasPendingModelChanges());
            var old = await db.Photos.SingleAsync(p => p.Id == oldId, Ct);
            Assert.Null(old.EditorialUploadedById);
            Assert.Equal(collection, old.CollectionId);
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(before), JsonNode.Parse(await HistoricalAsync(db, oldId))));

            var cover = PhotoMetadata.Pending("source.jpg", "image/jpeg", "editorial-covers/uploads/source.jpg", 100,
                BucketType.CheckIn, OwnerType.EditorialCollection, Guid.NewGuid());
            cover.EditorialUploadedById = Guid.NewGuid();
            db.Photos.Add(cover);
            await db.SaveChangesAsync(Ct);
            var rollback = db.GetService<IMigrator>().GenerateScript(Migration, Previous, MigrationsSqlGenerationOptions.NoTransactions);
            var rejected = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(rollback, Ct));
            Assert.Contains("Editorial cover bindings exist", rejected.MessageText);
            db.Photos.Remove(cover);
            await db.SaveChangesAsync(Ct);
            await db.GetService<IMigrator>().MigrateAsync(Previous, Ct);
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(before), JsonNode.Parse(await HistoricalAsync(db, oldId))));
        }
        finally { await LivePostgresServer.DropDatabaseAsync(connection); }
    }

    private static Task<string> HistoricalAsync(MediaDbContext db, Guid id) => db.Database.SqlQuery<string>($"""
        SELECT (to_jsonb(p)-'EditorialUploadedById'-'EditorialCropJson'-'EditorialSourceContentType')::text AS "Value"
        FROM "Photos" p WHERE p."Id"={id}
        """).SingleAsync(Ct);
}
