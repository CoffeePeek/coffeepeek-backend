using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using Npgsql;
namespace CoffeePeek.Shops.Persistance.Loyalty;
public sealed partial class LoyaltyProgramStore
{
    public async Task<LoyaltyBusinessDto> CreateBusinessAsync(CreateLoyaltyBusinessCommand command, CancellationToken ct)
    {
        Identity(command.ActorId, command.RequestId);
        var ids = Ids(command.ShopIds, 50);
        var title = command.Title?.Trim() ?? "";
        var hash = Hash(new { title, ids });
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LoyaltyPersonLock.LockAsync(db, ct, command.ActorId);
        var lockKey = "loyalty-create-business:" + command.ActorId + ":" + command.RequestId;
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))", ct);
        var bindings = await shops.ReadAsync(command.ActorId, ids, true, ct);
        if (bindings.Length != ids.Length) throw Missing();
        var receipt = await db.Set<LoyaltyOperationReceipt>().AsNoTracking().SingleOrDefaultAsync(x =>
            x.ActorId == command.ActorId && x.RequestId == command.RequestId && x.Operation == "CreateBusiness", ct);
        if (receipt is not null)
        {
            if (receipt.Fingerprint != hash) throw new ConflictException("Request id was reused.", "IDEMPOTENCY_CONFLICT");
            var replay = JsonSerializer.Deserialize<LoyaltyBusinessDto>(receipt.ResponseJson, Json)!;
            // Old receipts do not bypass current ownership/binding checks.
            await OwnerAsync(command.ActorId, replay.BusinessId, ct);
            await tx.CommitAsync(ct);
            return replay;
        }
        if (await db.Set<LoyaltyPoint>().AnyAsync(x => ids.Contains(x.ShopId) && x.IsActive, ct))
            throw new ConflictException("A shop already belongs to a Loyalty business.", "POINT_ALREADY_BOUND");
        var business = new LoyaltyBusiness(command.ActorId, title, Now);
        var points = bindings.Select(x => new LoyaltyPoint(business.Id, x.ShopId, x.OwnershipRevision, Now)).ToArray();
        var result = new LoyaltyBusinessDto(business.Id, business.Name, points.Select(x => x.Id).ToArray(), points.Select(x => x.ShopId).ToArray());
        db.Add(business); db.AddRange(points);
        db.Add(new LoyaltyOperationReceipt(business.Id, command.ActorId, command.RequestId, "CreateBusiness", hash, JsonSerializer.Serialize(result, Json), Now));
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { throw new ConflictException("A shop or request was concurrently bound.", "POINT_ALREADY_BOUND"); }
        await tx.CommitAsync(ct);
        return result;
    }
}
