using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Shops.Application.Features.Loyalty;

/// <summary>One ordered basket for accrual, a newly earned gift or an existing coupon.</summary>
public static class LoyaltyAccrualCalculator
{
    internal static ValidationException Invalid() => new("Invalid accrual basket.", "INVALID_REQUEST");

    public static void Validate(LoyaltyBasketLine[] lines, Guid? gift, LoyaltyOrderLimits limits,
        LoyaltyCouponSelection? existing = null)
    {
        if (lines is null || lines.Length == 0 || lines.Length > limits.MaxLines || gift == Guid.Empty) throw Invalid();
        if (existing != null && (gift.HasValue || existing.CouponId == Guid.Empty || existing.LineId == Guid.Empty)) throw Invalid();
        var ids = new HashSet<Guid>();
        var units = 0;
        foreach (var line in lines)
        {
            if (line is null || line.LineId == Guid.Empty || !ids.Add(line.LineId) || line.DrinkDefinitionId == Guid.Empty ||
                line.Quantity <= 0 || line.Quantity > limits.MaxUnits - units) throw Invalid();
            units += line.Quantity;
        }
        if ((gift ?? existing?.LineId) is { } selected && !ids.Contains(selected)) throw Invalid();
    }

    public static LoyaltyAccrualPlan Calculate(LoyaltyResolvedPresentationDto scoped, LoyaltyBasketLine[] lines,
        Guid? earnedRewardLineId, LoyaltyOrderLimits limits, LoyaltyCouponSelection? existing = null)
    {
        Validate(lines, earnedRewardLineId, limits, existing);
        var coupon = SelectedCoupon(scoped, lines, existing);
        var rule = scoped.Rule;
        var progress = scoped.Progress;
        var rewards = new Dictionary<int, Guid>();
        var normalized = new List<LoyaltyAccrualLine>(lines.Length);
        var gift = lines.SingleOrDefault(x => x.LineId == earnedRewardLineId);
        int? appliedCycle = null;

        // A selected benefit applies to the first unit of its line under the rule at that boundary.
        // Remove free units BEFORE counting: the gift cannot earn its own reward.
        foreach (var line in lines)
        {
            var selected = line.LineId == existing?.LineId;
            var percent = selected ? coupon!.DiscountPercent : null;
            var free = line == gift || selected && percent is null or 100m ? 1 : 0;
            var discounted = selected && free == 0 ? 1 : 0;
            var paid = line.Quantity - free;
            var eligible = rule.DiscountedAccrual ? paid : paid - discounted;
            var credited = 0;
            while (scoped.CanAccrue && credited < eligible && rule.PointIds.Contains(scoped.PointId) &&
                   rule.EligibleDrinkIds.Contains(line.DrinkDefinitionId))
            {
                var count = Math.Min(eligible - credited, rule.Threshold - progress);
                if (count <= 0) throw Invalid();
                credited += count;
                progress += count;
                if (progress != rule.Threshold) break;
                progress = 0;
                var cycle = rewards.Count + 1;
                rewards.Add(cycle, rule.RuleVersionId);
                if (gift != null && !appliedCycle.HasValue && rule.RewardDrinkIds.Contains(gift.DrinkDefinitionId))
                    appliedCycle = cycle;
                rule = scoped.NextRule ?? rule;
            }
            normalized.Add(new(line.LineId, line.DrinkDefinitionId, line.Quantity, paid, free, credited, discounted, percent));
        }

        if (gift != null && !appliedCycle.HasValue)
            throw new ConflictException("No matching reward was earned by paid units.", "COUPON_UNAVAILABLE");
        if (coupon == null && normalized.All(line => line.StampUnits == 0)) throw Invalid();
        return new(scoped.Progress, normalized.ToArray(), new(rule.RuleVersionId, progress, rule.Threshold), rewards, appliedCycle);
    }

    private static LoyaltyWalletCouponDto? SelectedCoupon(LoyaltyResolvedPresentationDto scoped, LoyaltyBasketLine[] lines,
        LoyaltyCouponSelection? existing)
    {
        if (existing is null)
        {
            if (!scoped.CanAccrue || scoped.Purpose != "Accrual" || !scoped.Rule.PointIds.Contains(scoped.PointId))
                throw new ValidationException("An accrual QR is required.", "INVALID_PRESENTATION");
            return null;
        }
        if (scoped.Purpose != "Redeem" || scoped.EligibleCoupons is not [var coupon] ||
            coupon.CouponId != existing.CouponId || coupon.MembershipId != scoped.MembershipId)
            throw new ValidationException("A matching coupon QR is required.", "INVALID_PRESENTATION");
        var selected = lines.Single(x => x.LineId == existing.LineId);
        if (!coupon.CanPresent || coupon.Status != "Available" || coupon.ExpiresAtUtc <= scoped.ServerTime ||
            coupon.DiscountPercent is <= 0 or > 100 || !coupon.DrinkIds.Contains(selected.DrinkDefinitionId))
            throw new ConflictException("Coupon does not apply.", "COUPON_UNAVAILABLE");
        return coupon;
    }
}
