using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Loyalty;

public sealed partial class LoyaltyOrderStore
{
    // Private quote data, never a new wallet or redemption endpoint.
    private sealed record CouponHold(Guid CouponId, long Revision, Guid? CampaignId, Guid? SourceOrderId, int? SourceCycle,
        decimal? DiscountPercent, DateTime ExpiresAt, Guid[] Drinks, Guid[] Points);

    private static ConflictException Unavailable() => new("Coupon is unavailable.", "COUPON_UNAVAILABLE");

    // The business and card have already been locked. Scope always comes from the original campaign
    // or completed cycle, never from the newest rule or a caller-provided set of points.
    private async Task<CouponHold> LockCoupon(LoyaltyMembership member, Guid id, Guid point, CancellationToken ct)
    {
        var coupon = await db.Set<LoyaltyCoupon>().FromSqlInterpolated(
            $"SELECT * FROM \"LoyaltyCoupons\" WHERE \"BusinessId\" = {member.BusinessId} AND \"Id\" = {id} FOR UPDATE")
            .AsNoTracking().SingleOrDefaultAsync(ct) ?? throw Unavailable();
        if (coupon.MembershipId != member.Id || coupon.UserId != member.UserId ||
            coupon.Status != LoyaltyCouponStatus.Available || coupon.ExpiresAtUtc <= Now) throw Unavailable();
        var points = await presentations.CouponPoints(member, coupon, ct);
        if (!points.Contains(point)) throw Unavailable();
        return new(id, coupon.Revision, coupon.CampaignId, coupon.SourceOrderId, coupon.SourceCycle,
            coupon.DiscountPercent, coupon.ExpiresAtUtc, coupon.DrinkIds, points.Order().ToArray());
    }

    private async Task<bool> IsPayable(LoyaltyOrder order, LoyaltyMembership member, Snapshot snapshot, CancellationToken ct)
    {
        if (member.Revision != snapshot.MembershipRevision) return false;
        var program = await db.Set<LoyaltyProgram>().AsNoTracking().SingleAsync(x =>
            x.BusinessId == member.BusinessId && x.Id == member.ProgramId, ct);
        if (program.Status != LoyaltyProgramStatus.Active &&
            !(snapshot.PausedRedemption && program.Status == LoyaltyProgramStatus.Paused)) return false;
        if (snapshot.Hold == null) return true;
        try
        {
            var current = await LockCoupon(member, snapshot.Hold.CouponId, order.PointId, ct);
            return LoyaltyProgramStore.Hash(current) == LoyaltyProgramStore.Hash(snapshot.Hold);
        }
        catch (ConflictException error) when (error.ErrorCode == "COUPON_UNAVAILABLE")
        {
            // A paid attempt must enter review rather than silently charging a replacement coupon.
            return false;
        }
    }

    private async Task Redeem(LoyaltyOrder order, CouponHold hold, DateTime now, CancellationToken ct)
    {
        var changed = await db.Set<LoyaltyCoupon>().Where(x => x.BusinessId == order.BusinessId &&
            x.Id == hold.CouponId && x.MembershipId == order.MembershipId && x.Revision == hold.Revision &&
            x.Status == LoyaltyCouponStatus.Available && x.ExpiresAtUtc > now)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, LoyaltyCouponStatus.Used)
                .SetProperty(x => x.Revision, x => x.Revision + 1), ct);
        if (changed != 1) throw Unavailable();
        db.Add(new LoyaltyLedgerEntry(order.BusinessId, order.MembershipId, order.ActorId, order.Id, hold.CouponId,
            null, LoyaltyLedgerKind.CouponRedeemed, 0, null, now));
    }
}
