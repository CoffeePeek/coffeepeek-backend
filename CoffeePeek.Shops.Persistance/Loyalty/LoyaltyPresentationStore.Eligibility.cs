using System.Text.Json;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Loyalty;

public sealed partial class LoyaltyPresentationStore
{
    private static ConflictException Unavailable() => new("Coupon is unavailable.", "COUPON_UNAVAILABLE");

    private async Task<(LoyaltyRuleDto Rule, LoyaltyRuleDto? Next, LoyaltyWalletCouponDto? Coupon, bool CanAccrue, int Progress)>
        Eligibility(LoyaltyMembership member, Guid? couponId, Guid? point, Guid? orderId, CancellationToken ct)
    {
        var business = member.BusinessId;
        var program = await db.Set<LoyaltyProgram>().AsNoTracking().SingleAsync(x => x.BusinessId == business && x.Id == member.ProgramId, ct);
        if (program.Status != LoyaltyProgramStatus.Active && !(couponId.HasValue && program.Status == LoyaltyProgramStatus.Paused))
            throw new ConflictException("The program is not active.", "PROGRAM_PAUSED");
        var rule = await programs.RuleDto(business, member.RuleVersionId, ct);
        var next = program.CurrentRuleVersionId is { } id && id != member.RuleVersionId ? await programs.RuleDto(business, id, ct) : null;
        var expired = (await programs.ExpiredCards(business, [member.Id], Now, ct)).Count > 0;
        // The register can only turn stamps into gift coupons. Other benefits, and a full card, belong to the guest scan.
        // So do expired stamps: only the scan writes them off, and the register must not count them towards a gift.
        var guestScanOnly = expired || rule.BenefitKind != LoyaltyBenefitKind.FreeDrink || member.Progress == rule.Threshold ||
            next is { BenefitKind: not LoyaltyBenefitKind.FreeDrink };
        if (guestScanOnly && couponId is null)
            throw new ConflictException("Stamps are added when the guest scans the café QR.", "GUEST_SCAN_REQUIRED");
        var coupon = couponId.HasValue ? await Coupon(member, couponId.Value, ct) : null;
        var scope = coupon is null ? rule.PointIds : await CouponPoints(member, coupon, ct);
        if (scope.Length == 0 || point.HasValue && !scope.Contains(point.Value)) throw LoyaltyPresentation.Invalid();
        var valid = await programs.ValidPoints(business, scope, ct, locked: true);
        if (valid.Length != scope.Length) throw LoyaltyPresentation.Invalid();

        var now = Now;
        if (coupon != null && coupon.ExpiresAtUtc <= now) throw Unavailable();
        if (await db.Set<LoyaltyOrder>().AnyAsync(x => x.BusinessId == business && x.MembershipId == member.Id &&
            x.Id != orderId && x.State == LoyaltyOrderState.Reserved && x.ExpiresAtUtc > now, ct))
            throw new ConflictException("The card already has a reservation.", "ORDER_BUSY");
        var eligible = coupon is null ? null : new LoyaltyWalletCouponDto(coupon.Id, member.Id, coupon.CampaignId.HasValue ? "Campaign" : "Reward",
            coupon.CampaignId, coupon.DrinkIds, coupon.DiscountPercent, coupon.ExpiresAtUtc, "Available", true);
        return (rule, next, eligible, !guestScanOnly && program.Status == LoyaltyProgramStatus.Active && (!point.HasValue || rule.PointIds.Contains(point.Value)),
            expired ? 0 : member.Progress);
    }

    private async Task<LoyaltyCoupon> Coupon(LoyaltyMembership member, Guid id, CancellationToken ct)
    {
        var coupon = await db.Set<LoyaltyCoupon>().AsNoTracking().SingleOrDefaultAsync(x => x.BusinessId == member.BusinessId &&
            x.Id == id && x.MembershipId == member.Id && x.UserId == member.UserId, ct) ?? throw Missing();
        if (coupon.Status != LoyaltyCouponStatus.Available || coupon.ExpiresAtUtc <= Now) throw Unavailable();
        return coupon;
    }

    internal async Task<Guid[]> CouponPoints(LoyaltyMembership member, LoyaltyCoupon coupon, CancellationToken ct)
    {
        var business = member.BusinessId;
        if (coupon.CampaignId is { } campaign)
        {
            if (!await db.Set<LoyaltyCampaign>().AnyAsync(x => x.BusinessId == business && x.Id == campaign &&
                x.ProgramId == member.ProgramId && x.Published, ct)) throw Unavailable();
            return await db.Set<LoyaltyCampaignPoint>().Where(x => x.BusinessId == business && x.CampaignId == campaign)
                .Select(x => x.PointId).ToArrayAsync(ct);
        }
        // Never substitute today's membership rule for the one that generated a previous reward.
        var payload = await db.Set<LoyaltyOrderSnapshot>().Where(x => x.BusinessId == business && x.OrderId == coupon.SourceOrderId)
            .Select(x => x.PayloadJson).SingleOrDefaultAsync(ct) ?? throw Unavailable();
        using var snapshot = JsonDocument.Parse(payload);
        var cycle = coupon.SourceCycle!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (!snapshot.RootElement.TryGetProperty("rewardRulesByCycle", out var rules) || rules.ValueKind != JsonValueKind.Object ||
            !rules.TryGetProperty(cycle, out var value) || value.ValueKind != JsonValueKind.String || !value.TryGetGuid(out var rule) ||
            !await db.Set<LoyaltyRuleVersion>().AnyAsync(x => x.BusinessId == business && x.ProgramId == member.ProgramId && x.Id == rule, ct))
            throw Unavailable();
        return (await programs.RuleDto(business, rule, ct)).PointIds;
    }
}
