using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
namespace CoffeePeek.Shops.Persistance.Loyalty;
public sealed partial class LoyaltyProgramStore
{
    public async Task<LoyaltyCardDto> JoinAsync(JoinLoyaltyProgramCommand command, CancellationToken ct)
    {
        Identity(command.ActorId, command.RequestId);
        var identity = await db.Set<LoyaltyProgram>().AsNoTracking().Where(x => x.Id == command.ProgramId).Select(x => new { x.BusinessId }).SingleOrDefaultAsync(ct) ?? throw Missing();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LoyaltyPersonLock.LockAsync(db, ct, command.ActorId);
        var business = await BusinessAsync(identity.BusinessId, ct);
        var program = await ProgramAsync(business.Id, command.ProgramId, ct);
        var hash = Hash(new { command.ProgramId });
        var receipt = await ReceiptAsync<LoyaltyCardDto>(command.ActorId, business.Id, command.RequestId, "JoinProgram", hash, ct);
        var member = await db.Set<LoyaltyMembership>().SingleOrDefaultAsync(x => x.BusinessId == business.Id && x.ProgramId == program.Id && x.UserId == command.ActorId, ct);
        if (receipt is not null)
        {
            if (member is null) throw Missing();
            await tx.CommitAsync(ct); return await CardDto(member, ct);
        }
        if (member is null)
        {
            if (program.Status != LoyaltyProgramStatus.Active) throw new ConflictException("Enrollment is paused or unavailable.", "PROGRAM_PAUSED");
            var rule = await RuleDto(business.Id, program.CurrentRuleVersionId!.Value, ct);
            RequireRegisterBenefit(rule);
            var bindings = await shops.ReadAsync(business.OwnerUserId, (await db.Set<LoyaltyPoint>().Where(x => x.BusinessId == business.Id && rule.PointIds.Contains(x.Id) && x.IsActive).Select(x => x.ShopId).ToArrayAsync(ct)), true, ct);
            var valid = await ValidPoints(business.Id, rule.PointIds, ct);
            if (valid.Length == 0 || valid.Length != rule.PointIds.Length || bindings.Length != rule.PointIds.Length) throw Missing();
            member = new LoyaltyMembership(business.Id, program.Id, command.ActorId, rule.RuleVersionId, rule.Threshold, Now);
            db.Add(member); await db.SaveChangesAsync(ct);
        }
        var result = await CardDto(member, ct);
        db.Add(new LoyaltyOperationReceipt(business.Id, command.ActorId, command.RequestId, "JoinProgram", hash, JsonSerializer.Serialize(result, Json), Now));
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return result;
    }
    public async Task<LoyaltyWalletPage> GetWalletAsync(GetLoyaltyWalletQuery query, CancellationToken ct)
    {
        PageIdentity(query.ActorId, query.Limit);
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var now = Now;
        var cursor = pages.Decode(query.Cursor, query.ActorId, "wallet");
        var keys = db.Set<LoyaltyMembership>().Where(x => x.UserId == query.ActorId).Select(x => new { x.Id, x.CreatedAtUtc, Kind = 0 })
            .Concat(db.Set<LoyaltyCoupon>().Where(x => x.UserId == query.ActorId).Select(x => new { x.Id, x.CreatedAtUtc, Kind = 1 }));
        if (cursor is not null) keys = keys.Where(x => EF.Functions.LessThan(ValueTuple.Create(x.CreatedAtUtc, x.Kind, x.Id), ValueTuple.Create(cursor.CreatedAtUtc, cursor.Kind, cursor.Id)));
        var found = await keys.OrderByDescending(x => x.CreatedAtUtc).ThenByDescending(x => x.Kind).ThenByDescending(x => x.Id).Take(query.Limit + 1).ToArrayAsync(ct);
        var selected = found.Take(query.Limit).ToArray();
        var cards = new List<LoyaltyCardDto>(); var coupons = new List<LoyaltyWalletCouponDto>();
        foreach (var key in selected)
        {
            if (key.Kind == 0)
            {
                var member = await db.Set<LoyaltyMembership>().AsNoTracking().SingleAsync(x => x.Id == key.Id && x.UserId == query.ActorId, ct);
                cards.Add(await CardDto(member, ct));
            }
            else
            {
                var coupon = await db.Set<LoyaltyCoupon>().AsNoTracking().SingleAsync(x => x.Id == key.Id && x.UserId == query.ActorId, ct);
                var reserved = await db.Set<LoyaltyOrder>().AnyAsync(x => x.BusinessId == coupon.BusinessId && x.SelectedCouponId == coupon.Id && x.State == LoyaltyOrderState.Reserved && x.ExpiresAtUtc > now, ct);
                var status = coupon.Status == LoyaltyCouponStatus.Available && coupon.ExpiresAtUtc <= now ? "Expired" :
                    coupon.Status == LoyaltyCouponStatus.Available && reserved ? "Reserved" : coupon.Status.ToString();
                coupons.Add(new(coupon.Id, coupon.MembershipId, coupon.CampaignId.HasValue ? "Campaign" : "Reward", coupon.CampaignId,
                    coupon.DrinkIds, coupon.DiscountPercent, coupon.ExpiresAtUtc, status, status == "Available"));
            }
        }
        var last = selected.LastOrDefault();
        var next = found.Length > query.Limit && last is not null ? pages.Encode(new(query.ActorId, "wallet", last.CreatedAtUtc, last.Kind, last.Id)) : null;
        await tx.CommitAsync(ct);
        return new(cards.ToArray(), coupons.ToArray(), next, now);
    }
    public async Task<LoyaltyHistoryPage> GetHistoryAsync(GetLoyaltyHistoryQuery query, CancellationToken ct)
    {
        PageIdentity(query.ActorId, query.Limit);
        var member = await db.Set<LoyaltyMembership>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == query.MembershipId && x.UserId == query.ActorId, ct) ?? throw Missing();
        var scope = "history:" + member.Id; var cursor = pages.Decode(query.Cursor, query.ActorId, scope);
        var rows = db.Set<LoyaltyLedgerEntry>().AsNoTracking().Where(x => x.BusinessId == member.BusinessId && x.MembershipId == member.Id);
        if (cursor is not null) rows = rows.Where(x => EF.Functions.LessThan(ValueTuple.Create(x.CreatedAtUtc, x.Id), ValueTuple.Create(cursor.CreatedAtUtc, cursor.Id)));
        var found = await rows.OrderByDescending(x => x.CreatedAtUtc).ThenByDescending(x => x.Id).Take(query.Limit + 1).ToArrayAsync(ct);
        var selected = found.Take(query.Limit).ToArray(); var last = selected.LastOrDefault();
        return new(selected.Select(x => new LoyaltyHistoryItem(x.Id, x.Kind, x.StampDelta, x.OrderId, x.CouponId, x.OriginEntryId, x.CreatedAtUtc)).ToArray(),
            found.Length > query.Limit && last is not null ? pages.Encode(new(query.ActorId, scope, last.CreatedAtUtc, 0, last.Id)) : null, Now);
    }
    private static void PageIdentity(Guid actor, int limit)
    {
        if (actor == Guid.Empty) throw new UnauthorizedException("Authentication required.");
        if (limit is < 1 or > 100) throw new ValidationException("Limit must be between one and one hundred.");
    }
}
