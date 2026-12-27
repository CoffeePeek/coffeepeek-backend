using CoffeePeek.Shops.Domain.Aggregates.AttributionAggregate;
using CoffeePeek.Shops.Persistance.AccountDeletion;
using Microsoft.EntityFrameworkCore;
namespace CoffeePeek.Shops.Persistance.Attribution;

public sealed partial class AttributionStore
{
    public async Task DeleteAccountAsync(Guid userId, CancellationToken ct)
    {
        await LockAsync("account:" + userId, ct);
        await DeletedAccountGuard.MarkAsync(db, userId, ct);
        var observers = await db.Set<AttributionObserver>().Where(x => x.UserId == userId).ToArrayAsync(ct);
        var observerIds = observers.Select(x => x.Id).ToArray();
        foreach (var id in observerIds.Order())
            await LockAsync("observer:" + id, ct);
        var touches = await db.Set<AttributionTouch>().Where(x => x.UserId == userId || observerIds.Contains(x.ObserverId)).ToArrayAsync(ct);
        var hashes = new[] { "publisher:", "campaign:", "link:", "share:", "claim:", "installation:", "download:" }.Select(prefix => AttributionSecrets.Hash(prefix + userId))
            .Concat(touches.Select(x => AttributionSecrets.Hash("touch:" + userId + ":" + x.ObservationId)))
            .Concat(touches.Select(x => AttributionSecrets.Hash("touch:guest:" + x.ObservationId))).ToArray();
        db.RemoveRange(await db.Set<AccountAttribution>().Where(x => x.UserId == userId).ToArrayAsync(ct));
        db.RemoveRange(await db.Set<AttributionConversionSnapshot>().Where(x => x.UserId == userId).ToArrayAsync(ct));
        db.RemoveRange(await db.Set<AttributionInstallation>().Where(x => x.UserId == userId || observerIds.Contains(x.ObserverId)).ToArrayAsync(ct));
        db.RemoveRange(await db.Set<AttributionOutboxEvent>().Where(x => x.UserId == userId || (x.ObserverId.HasValue && observerIds.Contains(x.ObserverId.Value))).ToArrayAsync(ct));
        db.RemoveRange(await db.Set<AttributionIdempotencyRecord>().Where(x => hashes.Contains(x.ScopeHash) || (x.ObserverId.HasValue && observerIds.Contains(x.ObserverId.Value))).ToArrayAsync(ct));
        db.RemoveRange(await db.Set<AttributionAuditEntry>().Where(x => x.ActorId == userId).ToArrayAsync(ct));
        foreach (var share in await db.Set<AcquisitionShare>().Where(x => x.OwnerUserId == userId).ToArrayAsync(ct))
            share.OwnerUserId = null;
        // Keep capability tombstones/FKs without account or SDK identity, so stale retries fail closed.
        foreach (var observer in observers)
        {
            observer.UserId = null;
            observer.RevokedAtUtc ??= Now;
            observer.SdkDistinctId = "";
            observer.ContextJson = "{}";
            observer.PermissionRevision = "erased";
        }
        db.RemoveRange(touches);
        await db.SaveChangesAsync(ct);
    }
}
