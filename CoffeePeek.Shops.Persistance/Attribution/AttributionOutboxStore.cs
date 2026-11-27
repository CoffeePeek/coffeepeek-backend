using CoffeePeek.Shops.Application.Features.Attribution;
using CoffeePeek.Shops.Domain.Aggregates.AttributionAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;
namespace CoffeePeek.Shops.Persistance.Attribution;

/// <summary>Short PostgreSQL leases with SKIP LOCKED and compare-and-set completion. HTTP never runs in a transaction.</summary>
public sealed class AttributionOutboxStore(ShopsDbContext db, TimeProvider clock) : IAttributionOutboxStore
{
    private DateTimeOffset Now => clock.GetUtcNow();
    public async Task<AttributionOutboxLease?> LeaseAsync(int batchSize, TimeSpan duration, CancellationToken ct)
    {
        var now = Now;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var first = await db.Set<AttributionOutboxEvent>().FromSqlInterpolated($"""
            SELECT * FROM "AttributionOutbox" WHERE "State"='pending'
            AND ("NextAttemptAtUtc" IS NULL OR "NextAttemptAtUtc" <= {now})
            AND ("LeaseUntilUtc" IS NULL OR "LeaseUntilUtc" <= {now})
            ORDER BY "CreatedAtUtc", "Id" LIMIT 1 FOR UPDATE SKIP LOCKED
            """).AsNoTracking().ToArrayAsync(ct);
        if (first.Length == 0)
            return null;
        var request = first[0].RequestId ?? Guid.CreateVersion7();
        // Retries of one logical request stay together, and never merge with another batch.
        if (!await AttributionDatabaseLocks.TryAsync(db, "request:" + request, ct))
            return null;
        var size = Math.Clamp(batchSize, 1, 50);
        var rows = first[0].RequestId is null
            ? await db.Set<AttributionOutboxEvent>().FromSqlInterpolated($"""
                SELECT * FROM "AttributionOutbox" WHERE "State"='pending' AND "RequestId" IS NULL
                AND ("NextAttemptAtUtc" IS NULL OR "NextAttemptAtUtc" <= {now})
                AND ("LeaseUntilUtc" IS NULL OR "LeaseUntilUtc" <= {now})
                ORDER BY "CreatedAtUtc", "Id" LIMIT {size} FOR UPDATE SKIP LOCKED
                """).ToArrayAsync(ct)
            : await db.Set<AttributionOutboxEvent>().FromSqlInterpolated($"""
                SELECT * FROM "AttributionOutbox" WHERE "State"='pending' AND "RequestId"={request}
                AND ("NextAttemptAtUtc" IS NULL OR "NextAttemptAtUtc" <= {now})
                AND ("LeaseUntilUtc" IS NULL OR "LeaseUntilUtc" <= {now})
                ORDER BY "CreatedAtUtc", "Id" LIMIT {size} FOR UPDATE SKIP LOCKED
                """).ToArrayAsync(ct);
        var token = Guid.NewGuid();
        foreach (var row in rows)
        {
            row.RequestId = request;
            row.LeaseToken = token;
            row.LeaseUntilUtc = now.Add(duration);
            row.Attempts++;
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        db.ChangeTracker.Clear();
        return new(token, request);
    }

    public async Task<AttributionDeliveryItem[]> ReadAsync(AttributionOutboxLease lease, CancellationToken ct)
    {
        var now = Now;
        var cutoff = now.AddDays(-90);
        return await (from e in db.Set<AttributionOutboxEvent>().AsNoTracking()
                      join o in db.Set<AttributionObserver>().AsNoTracking() on e.ObserverId equals o.Id into observers
                      from o in observers.DefaultIfEmpty()
                      where e.State == "pending" && e.LeaseToken == lease.Token && e.RequestId == lease.RequestId && e.LeaseUntilUtc > now
                      orderby e.CreatedAtUtc, e.Id
                      select new AttributionDeliveryItem(e.Id, e.UserId, o == null ? null : o.UserId, e.ObserverId,
                          o != null && o.RevokedAtUtc == null && o.AllowedUntilUtc > now && o.CreatedAtUtc > cutoff &&
                              (!e.UserId.HasValue || o.UserId == e.UserId),
                          e.Event, e.PermissionBasis, e.UserId.HasValue ? e.PermissionRevision : o == null ? "" : o.PermissionRevision,
                          e.PayloadJson, e.OccurredAtUtc, e.CreatedAtUtc, e.Attempts)).ToArrayAsync(ct);
    }

    public async Task<AttributionSendPermit> PrepareSendAsync(AttributionOutboxLease lease, Guid[] eventIds, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var metadata = await ReadAsync(lease, ct);
        var keys = metadata.Where(x => eventIds.Contains(x.Id)).SelectMany(x => new[] {
            x.UserId.HasValue ? "account:" + x.UserId : null,
            x.ObserverUserId.HasValue ? "account:" + x.ObserverUserId : null,
            x.ObserverId.HasValue ? "observer:" + x.ObserverId : null }).Where(x => x != null).Distinct().Order(StringComparer.Ordinal);
        foreach (var key in keys)
            await AttributionDatabaseLocks.AcquireAsync(db, key!, ct);
        var now = Now;
        var cutoff = now.AddDays(-7);
        var rows = await db.Set<AttributionOutboxEvent>().FromSqlInterpolated($"""
            SELECT * FROM "AttributionOutbox" WHERE "State"='pending' AND "LeaseToken"={lease.Token}
            AND "RequestId"={lease.RequestId} AND "LeaseUntilUtc">{now} AND "Id"=ANY({eventIds})
            FOR UPDATE
            """).ToArrayAsync(ct);
        var current = (await ReadAsync(lease, ct)).ToDictionary(x => x.Id);
        var valid = rows.Where(x => x.CreatedAtUtc > cutoff && current.TryGetValue(x.Id, out var item) && item.ObserverValid).ToArray();
        // Header attempts count actual sends, independently of deferred permission checks/leases.
        var previous = await db.Set<AttributionOutboxEvent>().Where(x => x.RequestId == lease.RequestId).MaxAsync(x => (int?)x.TransportAttempts, ct) ?? 0;
        foreach (var row in valid)
            row.TransportAttempts = previous + 1;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        db.ChangeTracker.Clear();
        return new(valid.Select(x => x.Id).ToArray(), previous + 1);
    }

    public async Task CompleteAsync(AttributionOutboxLease lease, IReadOnlyCollection<AttributionDeliveryOutcome> outcomes, CancellationToken ct)
    {
        var ids = outcomes.Select(x => x.EventId).ToArray();
        if (ids.Length == 0)
            return;
        var now = Now;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var rows = await db.Set<AttributionOutboxEvent>().FromSqlInterpolated($"""
            SELECT * FROM "AttributionOutbox" WHERE "State"='pending' AND "LeaseToken"={lease.Token}
            AND "RequestId"={lease.RequestId} AND "LeaseUntilUtc">{now} AND "Id"=ANY({ids}) FOR UPDATE
            """).ToArrayAsync(ct);
        var results = outcomes.ToDictionary(x => x.EventId);
        foreach (var row in rows)
        {
            var result = results[row.Id];
            if (result.State is not ("pending" or "accepted" or "dropped" or "cancelled" or "dead_letter"))
                throw new InvalidOperationException("Unknown outbox outcome.");
            // No HTTP request existed for a permission-deferred event. Do not later append its first send to another request's retry cohort.
            if (row.TransportAttempts == 0 && result.State == "pending" && result.Code == "permission_unavailable") row.RequestId = null;
            row.State = result.State;
            row.LastOutcomeCode = result.Code;
            row.LastHttpStatus = result.HttpStatus;
            row.LeaseToken = null;
            row.LeaseUntilUtc = null;
            row.NextAttemptAtUtc = result.NextAttemptAtUtc;
            if (row.State != "pending")
            {
                row.CompletedAtUtc = now;
                row.PayloadJson = "{}";
                row.NextAttemptAtUtc = null;
            }
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        db.ChangeTracker.Clear();
    }

    public async Task CancelAccountAsync(Guid accountId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await AttributionDatabaseLocks.AcquireAsync(db, "account:" + accountId, ct);
        var observers = db.Set<AttributionObserver>().Where(x => x.UserId == accountId).Select(x => x.Id);
        await db.Set<AttributionOutboxEvent>().Where(x => x.State == "pending" &&
            (x.UserId == accountId || (x.ObserverId.HasValue && observers.Contains(x.ObserverId.Value))))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "cancelled").SetProperty(x => x.PayloadJson, "{}")
                .SetProperty(x => x.CompletedAtUtc, (DateTimeOffset?)Now).SetProperty(x => x.LeaseToken, (Guid?)null)
                .SetProperty(x => x.LeaseUntilUtc, (DateTimeOffset?)null).SetProperty(x => x.NextAttemptAtUtc, (DateTimeOffset?)null)
                .SetProperty(x => x.LastOutcomeCode, "account_not_permitted"), ct);
        await tx.CommitAsync(ct);
    }
    public async Task<AttributionOutboxStatus> StatusAsync(CancellationToken ct)
    {
        var counts = await db.Set<AttributionOutboxEvent>().AsNoTracking().Where(x => x.State == "pending" || x.State == "dead_letter")
            .GroupBy(x => x.State).Select(group => new { State = group.Key, Count = group.LongCount(), Oldest = group.Min(x => x.CreatedAtUtc) }).ToArrayAsync(ct);
        var pending = counts.SingleOrDefault(x => x.State == "pending");
        return new(pending?.Count ?? 0, counts.SingleOrDefault(x => x.State == "dead_letter")?.Count ?? 0, pending?.Oldest);
    }
    public Task<Dictionary<Guid, Guid?>> ShareOwnersAsync(Guid[] ids, CancellationToken ct) => db.Set<AcquisitionShare>()
        .AsNoTracking().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.OwnerUserId, ct);
}
