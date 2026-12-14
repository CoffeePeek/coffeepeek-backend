using System.Text.Json.Serialization;

namespace CoffeePeek.Shops.Application.Features.Loyalty;

/// <summary>Safe staff projection of an unpaid reservation; not a payment or a wallet grant.</summary>
public sealed record LoyaltyWorkQuoteDto(Guid OrderId, Guid QuoteId, int QuoteRevision, string State,
    Guid PointId, DateTime CreatedAt, DateTime ExpiresAt, DateTime ServerTime, LoyaltyRuleDto[] RuleSnapshots,
    LoyaltyAccrualLine[] NormalizedLines, int StampsBefore, int StampsAfter, LoyaltyQuoteCycleDto[] Cycles,
    LoyaltyQuoteRewardPreviewDto[] IssuedRewardPreview, LoyaltyQuoteSelectionDto SelectedBenefit,
    LoyaltyQuoteCouponOutcomeDto ExpectedCouponOutcome)
{
    internal static LoyaltyWorkQuoteDto From(LoyaltyQuote quote, Guid? earnedRewardLineId)
    {
        var plan = quote.Plan;
        var groups = plan.RewardRulesByCycle.OrderBy(x => x.Key).GroupBy(x => x.Value).ToArray();
        var cycles = groups.Select(g => new LoyaltyQuoteCycleDto(g.Key, g.Count())).ToArray();
        var preview = groups.Select(g =>
        {
            var rule = quote.RuleSnapshots.Single(x => x.RuleVersionId == g.Key);
            return new LoyaltyQuoteRewardPreviewDto(g.Key, g.Count(c => c.Key != plan.AppliedCycle),
                rule.RewardDrinkIds, rule.RewardValidityDays);
        }).Where(x => x.Count > 0).ToArray();
        var (selected, outcome) = quote.ExistingCoupon is { } existing
            ? (new LoyaltyQuoteSelectionDto("ExistingCoupon", existing.LineId, existing.CouponId),
                new LoyaltyQuoteCouponOutcomeDto("UseExisting", existing.LineId))
            : earnedRewardLineId is { } earned
                ? (new LoyaltyQuoteSelectionDto("EarnedReward", earned), new LoyaltyQuoteCouponOutcomeDto("UseEarned", earned))
                : (new LoyaltyQuoteSelectionDto("None"), new LoyaltyQuoteCouponOutcomeDto("None"));
        return new(quote.OrderId, quote.QuoteId, quote.QuoteRevision, "Reserved", quote.PointId, quote.CreatedAt,
            quote.ExpiresAt, quote.ServerTime, quote.RuleSnapshots, plan.NormalizedLines, plan.StampsBefore,
            plan.CardAfter.Progress, cycles, preview, selected, outcome);
    }
}

public sealed record LoyaltyQuoteCycleDto(Guid RuleVersionId, int IssuedRewardCount);
public sealed record LoyaltyQuoteRewardPreviewDto(Guid RuleVersionId, int Count, Guid[] RewardDrinkDefinitionIds, int ValidityDays);
public sealed record LoyaltyQuoteSelectionDto(string Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? LineId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? CouponId = null);
public sealed record LoyaltyQuoteCouponOutcomeDto(string Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? LineId = null);
