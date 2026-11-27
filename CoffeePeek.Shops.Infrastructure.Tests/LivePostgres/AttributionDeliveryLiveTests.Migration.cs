using System.Text.Json;
using CoffeePeek.Shops.Domain.Aggregates.AttributionAggregate;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

public sealed partial class AttributionDeliveryLiveTests
{
    [Fact]
    public async Task DeliveryMigrationBackfillsExistingAuthorityAndRollsBackErasedHashesWithoutCollisions()
    {
        const string core = "20261127132504_AddAttributionCore";
        await using var db = database.Context();
        await db.GetService<IMigrator>().MigrateAsync(core, Ct);
        var actor = Guid.NewGuid();
        var observer = Guid.NewGuid();
        var touch = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var now = clock.Now;
        var allowed = now.AddHours(24);
        var receiptExpiry = now.AddDays(30);
        var source = "{\"source\":\"instagram\",\"medium\":\"organic_social\"}";
        var payload = "{\"properties\":{\"client_platform\":\"web\"}}";
        var emptyContext = "{}";
        var deduplication = "migration:" + eventId;
        var hash = new string('a', 64);
        var receiptHash = new string('b', 64);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "AttributionObservers" ("Id","TokenHash","UserId","SdkDistinctId","ContextJson","PermissionBasis","PermissionRevision","CreatedAtUtc","AllowedUntilUtc")
            VALUES ({observer},{hash},{actor},{actor.ToString()},{emptyContext}::jsonb,'browser_opt_in','before-sender',{now},{allowed});
            INSERT INTO "AttributionTouches" ("Id","ObservationId","ObserverId","UserId","SourceJson","Method","ReceiptHash","ReceiptExpiresAtUtc","ObservedAtUtc","ReceivedAtUtc")
            VALUES ({touch},{Guid.NewGuid()},{observer},{actor},{source}::jsonb,'tracked_link',{receiptHash},{receiptExpiry},{now},{now});
            INSERT INTO "AccountAttributions" ("UserId","FirstKnownTouchId","LastNonDirectTouchId","Revision","UpdatedAtUtc")
            VALUES ({actor},{touch},{touch},1,{now});
            INSERT INTO "AttributionOutbox" ("Id","DeduplicationKey","ObserverId","UserId","Event","PayloadJson","State","OccurredAtUtc","CreatedAtUtc","Attempts")
            VALUES ({eventId},{deduplication},{observer},{actor},'acquisition_touch_observed',{payload}::jsonb,'pending',{now},{now},0);
            """, Ct);
        await db.Database.MigrateAsync(Ct);
        var queued = await db.Set<AttributionOutboxEvent>().AsNoTracking().SingleAsync(Ct);
        Assert.Equal("browser_opt_in", queued.PermissionBasis);
        Assert.Equal("before-sender", queued.PermissionRevision);
        var first = await db.Set<AccountAttribution>().AsNoTracking().SingleAsync(Ct);
        using (var snapshot = JsonDocument.Parse(first.FirstKnownSnapshotJson!))
        {
            Assert.Equal("instagram", snapshot.RootElement.GetProperty("source").GetProperty("source").GetString());
            Assert.False(snapshot.RootElement.TryGetProperty("observerId", out _));
        }
        for (var i = 0; i < 2; i++)
        {
            var erased = Evidence(observer, now.AddDays(-31), actor);
            erased.ReceiptHash = null;
            db.Add(erased);
        }
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        await db.GetService<IMigrator>().MigrateAsync(core, Ct);
        var hashes = await db.Set<AttributionTouch>().AsNoTracking().Select(x => x.ReceiptHash).ToArrayAsync(Ct);
        Assert.Equal(3, hashes.Distinct().Count());
        Assert.All(hashes, x => Assert.False(string.IsNullOrEmpty(x)));
        await db.Database.MigrateAsync(Ct);
        Assert.False(db.Database.HasPendingModelChanges());
    }
}
