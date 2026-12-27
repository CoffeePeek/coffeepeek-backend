using System.Text.Json;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Loyalty;

public sealed partial class LoyaltyPresentationStore
{
    private const string Issued = "CheckinQrV1";
    private const string Credited = "CheckinCreditV1";
    private const string Prefix = "CPCHK1:";
    private sealed record Ticket(Guid Shop, Guid Point, Guid Program, Guid Nonce, DateTime Until);

    private IQueryable<LoyaltyOperationReceipt> Tickets =>
        db.Set<LoyaltyOperationReceipt>().AsNoTracking().Where(x => x.Operation == Issued);

    private static Ticket Payload(LoyaltyOperationReceipt row) =>
        JsonSerializer.Deserialize<Ticket>(row.ResponseJson) ?? throw Missing();

    // Domain separation: a check-in QR never resolves as a payment presentation.
    private string Code(Ticket ticket) => Prefix + Hash(Prefix + tokens.Mint(ticket.Nonce)).ToLowerInvariant();

    private Task<bool> IsCredited(LoyaltyOperationReceipt ticket, CancellationToken ct) =>
        db.Set<LoyaltyOperationReceipt>().AnyAsync(x => x.BusinessId == ticket.BusinessId &&
            x.ActorId == ticket.ActorId && x.RequestId == ticket.RequestId && x.Operation == Credited, ct);

    private LoyaltyCheckinDto Result(Guid id, Ticket ticket, bool credited, bool reveal = false)
    {
        var now = Now;
        var state = credited ? "credited" : ticket.Until <= now ? "expired" : "pending";
        return new(id, ticket.Shop, reveal && state == "pending" ? Code(ticket) : null, ticket.Until, state, now);
    }

    public async Task<LoyaltyCheckinDto> CheckinAsync(LoyaltyCheckinCommand command, CancellationToken ct)
    {
        Actor(command.ActorId);
        var actor = command.ActorId;
        var attempt = command.CheckInAttemptId;
        var shop = command.CoffeeShopId;
        var owned = Tickets.Where(x => x.ActorId == actor && x.RequestId == attempt);
        if (command.ReadOnly)
        {
            var row = await owned.SingleOrDefaultAsync(ct) ?? throw Missing();
            return Result(attempt, Payload(row), await IsCredited(row, ct));
        }

        if (shop == Guid.Empty) throw Missing();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // A scan stores the guest's id as well as the barista's.
        var scanned = command.ScanToken is { } scan ? Hash(scan) : null;
        var guest = scanned is null ? null : await Tickets.Where(x => x.Fingerprint == scanned)
            .Select(x => (Guid?)x.ActorId).FirstOrDefaultAsync(ct);
        await LoyaltyPersonLock.LockAsync(db, ct, guest is { } other ? [actor, other] : [actor]);
        var point = await db.Set<LoyaltyPoint>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.ShopId == shop && x.IsActive, ct) ?? throw Missing();
        var business = point.BusinessId;
        var token = command.ScanToken;
        if (token is null)
        {
            if (attempt == Guid.Empty) throw new ValidationException("Attempt id required.", "INVALID_REQUEST");
            // Serialize attempts across shops as well as against concurrent issue calls.
            var lockKey = BitConverter.ToInt64(attempt.ToByteArray());
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockKey})", ct);
            await programs.BusinessAsync(business, ct);
            if ((await programs.ValidPoints(business, [point.Id], ct, locked: true)).Length != 1) throw Missing();
        }
        else
        {
            if (token.Length != Prefix.Length + 64 || !token.StartsWith(Prefix, StringComparison.Ordinal)) throw Missing();
            await work.RequirePointAsync(actor, business, point.Id, ct);
        }

        var program = await db.Set<LoyaltyProgram>().AsNoTracking().SingleOrDefaultAsync(p =>
            p.BusinessId == business && p.Status == LoyaltyProgramStatus.Active &&
            db.Set<LoyaltyRulePoint>().Any(r => r.BusinessId == business && r.PointId == point.Id &&
                r.RuleVersionId == p.CurrentRuleVersionId), ct) ?? throw Missing();

        if (token is not null)
        {
            var fingerprint = Hash(token);
            var row = await Tickets.SingleOrDefaultAsync(x => x.BusinessId == business &&
                x.Fingerprint == fingerprint, ct) ?? throw Missing();
            var ticket = Payload(row);
            if (ticket.Shop != shop || ticket.Point != point.Id || ticket.Program != program.Id || Code(ticket) != token)
                throw Missing();
            if (await IsCredited(row, ct)) return Result(row.RequestId, ticket, true);
            if (ticket.Until <= Now) return Result(row.RequestId, ticket, false);
            // Durable credit under the existing unique (business, actor, operation, request) key.
            // No payment, coupon, stamp or public check-in is created by a scan.
            db.Add(new LoyaltyOperationReceipt(business, row.ActorId, row.RequestId, Credited, fingerprint,
                JsonSerializer.Serialize(new { ticket.Shop, ticket.Point, ticket.Program, StaffId = actor }), Now));
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Result(row.RequestId, ticket, true);
        }

        var existing = await owned.SingleOrDefaultAsync(ct);
        if (existing != null)
        {
            var prior = Payload(existing);
            if (existing.BusinessId != business || prior.Shop != shop || prior.Point != point.Id || prior.Program != program.Id)
                throw new ConflictException("Attempt is bound to another point.", "CHECKIN_CONFLICT");
            if (await IsCredited(existing, ct)) return Result(attempt, prior, true);
            if (prior.Until > Now) return Result(attempt, prior, false, true);
            await owned.ExecuteDeleteAsync(ct);
        }
        var fresh = new Ticket(shop, point.Id, program.Id, Guid.NewGuid(), Now.AddMinutes(2));
        db.Add(new LoyaltyOperationReceipt(business, actor, attempt, Issued, Hash(Code(fresh)),
            JsonSerializer.Serialize(fresh), Now));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result(attempt, fresh, false, true);
    }
}
