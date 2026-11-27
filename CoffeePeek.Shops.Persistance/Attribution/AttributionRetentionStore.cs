using System.Text.Json;
using CoffeePeek.Shops.Application.Features.Attribution;
using CoffeePeek.Shops.Domain.Aggregates.AttributionAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
namespace CoffeePeek.Shops.Persistance.Attribution;

/// <summary>Bounded deletion/redaction in FK order. Retention runs independently of collection/delivery configuration.</summary>
public sealed class AttributionRetentionStore(ShopsDbContext db, TimeProvider clock, IOptions<AttributionOptions> collection) : IAttributionRetentionStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public async Task<int> RunBatchAsync(int batchSize, CancellationToken ct)
    {
        var size = Math.Clamp(batchSize, 1, 1000);
        var now = clock.GetUtcNow();
        var days7 = now.AddDays(-7);
        var days90 = now.AddDays(-90);
        var months13 = now.AddMonths(-13);
        var count = 0;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await AttributionDatabaseLocks.TryAsync(db, "retention", ct))
            return 0;
        var outbox = db.Set<AttributionOutboxEvent>();
        var expired = outbox.Where(x => x.State == "pending" && x.CreatedAtUtc <= days7).OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id).Take(size).Select(x => x.Id);
        count += await outbox.Where(x => expired.Contains(x.Id)).ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "dead_letter")
            .SetProperty(x => x.PayloadJson, "{}").SetProperty(x => x.CompletedAtUtc, (DateTimeOffset?)now)
            .SetProperty(x => x.LastOutcomeCode, "retry_window_expired").SetProperty(x => x.LeaseToken, (Guid?)null)
            .SetProperty(x => x.LeaseUntilUtc, (DateTimeOffset?)null).SetProperty(x => x.NextAttemptAtUtc, (DateTimeOffset?)null), ct);
        var validObservers = db.Set<AttributionObserver>().Where(x => x.RevokedAtUtc == null && x.AllowedUntilUtc > now && x.CreatedAtUtc > days90).Select(x => x.Id);
        var denied = outbox.Where(x => x.State == "pending" && (!collection.Value.AnalyticsEnabled || !x.ObserverId.HasValue || !validObservers.Contains(x.ObserverId.Value)))
            .OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id).Take(size).Select(x => x.Id);
        count += await outbox.Where(x => denied.Contains(x.Id)).ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "cancelled")
            .SetProperty(x => x.PayloadJson, "{}").SetProperty(x => x.CompletedAtUtc, (DateTimeOffset?)now)
            .SetProperty(x => x.LastOutcomeCode, "observer_not_permitted").SetProperty(x => x.LeaseToken, (Guid?)null)
            .SetProperty(x => x.LeaseUntilUtc, (DateTimeOffset?)null).SetProperty(x => x.NextAttemptAtUtc, (DateTimeOffset?)null), ct);
        var terminal = outbox.Where(x => x.State != "pending" && x.PayloadJson != "{}").OrderBy(x => x.CreatedAtUtc).Take(size).Select(x => x.Id);
        count += await outbox.Where(x => terminal.Contains(x.Id)).ExecuteUpdateAsync(s => s.SetProperty(x => x.PayloadJson, "{}"), ct);
        var receipts = db.Set<AttributionTouch>().Where(x => x.ReceiptHash != null && x.ReceiptExpiresAtUtc <= now).OrderBy(x => x.ReceiptExpiresAtUtc).Take(size).Select(x => x.Id);
        count += await db.Set<AttributionTouch>().Where(x => receipts.Contains(x.Id)).ExecuteUpdateAsync(s => s.SetProperty(x => x.ReceiptHash, (string?)null), ct);
        var replay = db.Set<AttributionIdempotencyRecord>().Where(x => x.ExpiresAtUtc <= now && x.ProtectedResponse != "").OrderBy(x => x.ExpiresAtUtc).Take(size).Select(x => x.Id);
        count += await db.Set<AttributionIdempotencyRecord>().Where(x => replay.Contains(x.Id)).ExecuteUpdateAsync(s => s.SetProperty(x => x.ProtectedResponse, ""), ct);
        count += await outbox.Where(x => outbox.Where(e => e.State != "pending" &&
                (e.State == "accepted" ? e.CompletedAtUtc <= days90 : e.CreatedAtUtc <= days90))
            .OrderBy(e => e.CreatedAtUtc).Take(size).Select(e => e.Id).Contains(x.Id)).ExecuteDeleteAsync(ct);
        count += await db.Set<AttributionIdempotencyRecord>().Where(x => db.Set<AttributionIdempotencyRecord>().Where(e => e.CreatedAtUtc <= days90)
            .OrderBy(e => e.CreatedAtUtc).Take(size).Select(e => e.Id).Contains(x.Id)).ExecuteDeleteAsync(ct);
        // Capture the minimal first-known source before ON DELETE SET NULL detaches its old Touch.
        var oldFirst = await (from a in db.Set<AccountAttribution>()
                              join t in db.Set<AttributionTouch>() on a.FirstKnownTouchId equals t.Id
                              where a.FirstKnownSnapshotJson == null && t.ObservedAtUtc <= days90
                              orderby t.ObservedAtUtc
                              select new
                              {
                                  Account = a,
                                  Touch = t
                              }).Take(size).ToArrayAsync(ct);
        foreach (var row in oldFirst)
            row.Account.FirstKnownSnapshotJson = JsonSerializer.Serialize(new AttributionFirstSourceSnapshot(
                JsonSerializer.Deserialize<CoffeePeek.Contract.Dtos.Attribution.AttributionSourceDto>(row.Touch.SourceJson, Json)!, row.Touch.ObservedAtUtc, row.Touch.Method), Json);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        count += oldFirst.Length;
        count += await db.Set<AttributionTouch>().Where(x => db.Set<AttributionTouch>().Where(e => e.ObservedAtUtc <= days90)
            .OrderBy(e => e.ObservedAtUtc).Take(size).Select(e => e.Id).Contains(x.Id)).ExecuteDeleteAsync(ct);
        count += await db.Set<AttributionClick>().Where(x => db.Set<AttributionClick>().Where(e => e.ObservedAtUtc <= days90)
            .OrderBy(e => e.ObservedAtUtc).Take(size).Select(e => e.Id).Contains(x.Id)).ExecuteDeleteAsync(ct);
        count += await db.Set<AttributionInstallation>().Where(x => db.Set<AttributionInstallation>().Where(e => e.ObservedAtUtc <= months13)
            .OrderBy(e => e.ObservedAtUtc).Take(size).Select(e => e.Id).Contains(x.Id)).ExecuteDeleteAsync(ct);
        count += await db.Set<AttributionConversionSnapshot>().Where(x => db.Set<AttributionConversionSnapshot>().Where(e => e.OccurredAtUtc <= months13)
            .OrderBy(e => e.OccurredAtUtc).Take(size).Select(e => e.Id).Contains(x.Id)).ExecuteDeleteAsync(ct);
        var observers = await db.Set<AttributionObserver>().Where(x => x.CreatedAtUtc <= days90 && x.PermissionRevision != "erased")
            .OrderBy(x => x.CreatedAtUtc).Take(size).ToArrayAsync(ct);
        foreach (var o in observers)
        {
            o.UserId = null;
            o.SdkDistinctId = "";
            o.ContextJson = "{}";
            o.TokenHash = AttributionSecrets.Hash(AttributionSecrets.Token());
            o.PermissionBasis = "";
            o.PermissionRevision = "erased";
            o.RevokedAtUtc ??= now;
        }
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        count += observers.Length;
        count += await db.Set<AttributionObserver>().Where(x => x.CreatedAtUtc <= days90 &&
            !db.Set<AttributionTouch>().Any(t => t.ObserverId == x.Id) && !db.Set<AttributionClick>().Any(t => t.ObserverId == x.Id) &&
            !db.Set<AttributionInstallation>().Any(t => t.ObserverId == x.Id)).OrderBy(x => x.CreatedAtUtc).Take(size).ExecuteDeleteAsync(ct);
        await tx.CommitAsync(ct);
        return count;
    }
}
