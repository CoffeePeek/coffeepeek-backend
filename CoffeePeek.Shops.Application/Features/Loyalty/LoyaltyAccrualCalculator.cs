using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Shops.Application.Features.Loyalty;

/// <summary>Accrual presentation only. Basket order determines which terms apply at a version boundary.</summary>
public static class LoyaltyAccrualCalculator
{
    internal static ValidationException Invalid() => new("Invalid accrual basket.", "INVALID_REQUEST");

    public static void Validate(LoyaltyBasketLine[] lines, Guid? gift, LoyaltyOrderLimits limits)
    {
        if (lines is null || lines.Length == 0 || lines.Length > limits.MaxLines || gift == Guid.Empty) throw Invalid();
        var ids = new HashSet<Guid>();
        var units = 0;
        foreach (var line in lines)
        {
            if (line is null || line.LineId == Guid.Empty || !ids.Add(line.LineId) || line.DrinkDefinitionId == Guid.Empty ||
                line.Quantity <= 0 || line.Quantity > limits.MaxUnits - units) throw Invalid();
            units += line.Quantity;
        }
        if (gift.HasValue && !ids.Contains(gift.Value)) throw Invalid();
    }

    public static LoyaltyAccrualPlan Calculate(LoyaltyResolvedPresentationDto scoped, LoyaltyBasketLine[] lines,
        Guid? earnedRewardLineId, LoyaltyOrderLimits limits)
    {
        Validate(lines, earnedRewardLineId, limits);
        if (!scoped.CanAccrue || scoped.Purpose != "Accrual" || !scoped.Rule.PointIds.Contains(scoped.PointId))
            throw new ValidationException("An accrual QR is required.", "INVALID_PRESENTATION");
        var rule = scoped.Rule;
        var progress = scoped.Progress;
        var rewards = new Dictionary<int, Guid>();
        var normalized = new List<LoyaltyAccrualLine>(lines.Length);
        var gift = lines.SingleOrDefault(x => x.LineId == earnedRewardLineId);
        int? appliedCycle = null;

        // Remove the gift BEFORE counting: the free drink cannot earn its own reward.
        foreach (var line in lines)
        {
            var free = line == gift ? 1 : 0;
            var paid = line.Quantity - free;
            var credited = 0;
            while (credited < paid && rule.PointIds.Contains(scoped.PointId) && rule.EligibleDrinkIds.Contains(line.DrinkDefinitionId))
            {
                var count = Math.Min(paid - credited, rule.Threshold - progress);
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
            normalized.Add(new(line.LineId, line.DrinkDefinitionId, line.Quantity, paid, free, credited));
        }

        if (gift != null && !appliedCycle.HasValue)
            throw new ConflictException("No matching reward was earned by paid units.", "COUPON_UNAVAILABLE");
        if (normalized.All(line => line.StampUnits == 0)) throw Invalid();
        return new(scoped.Progress, normalized.ToArray(), new(rule.RuleVersionId, progress, rule.Threshold), rewards, appliedCycle);
    }
}
