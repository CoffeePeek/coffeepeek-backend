using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;
namespace CoffeePeek.Shops.Persistance.Loyalty;
public sealed partial class LoyaltyProgramStore
{
    internal async Task<LoyaltyRuleDto> RuleDto(Guid business, Guid id, CancellationToken ct)
    {
        var rule = await db.Set<LoyaltyRuleVersion>().AsNoTracking().SingleAsync(x => x.BusinessId == business && x.Id == id, ct);
        var points = await db.Set<LoyaltyRulePoint>().Where(x => x.BusinessId == business && x.RuleVersionId == id).Select(x => x.PointId).OrderBy(x => x).ToArrayAsync(ct);
        return Map(rule, points);
    }
    private static LoyaltyRuleDto Map(LoyaltyRuleVersion rule, Guid[] points) =>
        new(rule.Id, rule.Number, rule.Threshold, rule.EligibleDrinkIds, rule.RewardDrinkIds, points, rule.DiscountedAccrual, rule.RewardValidityDays,
            rule.BenefitKind, rule.DiscountPercent, rule.StampIntervalHours, rule.PrintedQrStamps, rule.StampValidityDays);
    private async Task<LoyaltyOwnerProgramDto> OwnerProgramDto(LoyaltyProgram program, CancellationToken ct)
    {
        var draft = await db.Set<LoyaltyProgramDraft>().AsNoTracking().SingleAsync(x => x.BusinessId == program.BusinessId && x.ProgramId == program.Id, ct);
        return new(program.BusinessId, program.Id, program.Name, program.Status, program.Revision,
            new(draft.Name, draft.Threshold, draft.EligibleDrinkIds, draft.RewardDrinkIds, draft.PointIds, draft.DiscountedAccrual, draft.RewardValidityDays,
                draft.BenefitKind, draft.DiscountPercent, draft.StampIntervalHours, draft.PrintedQrStamps, draft.StampValidityDays),
            program.CurrentRuleVersionId is { } id ? await RuleDto(program.BusinessId, id, ct) : null);
    }
    private Task<Guid[]> CampaignPoints(LoyaltyCampaign campaign, CancellationToken ct) => db.Set<LoyaltyCampaignPoint>()
        .Where(x => x.BusinessId == campaign.BusinessId && x.CampaignId == campaign.Id).Select(x => x.PointId).OrderBy(x => x).ToArrayAsync(ct);
    private async Task<LoyaltyCampaignDto> CampaignDto(LoyaltyCampaign campaign, CancellationToken ct) =>
        new(campaign.BusinessId, campaign.Id, campaign.ProgramId, campaign.Name, campaign.Kind, campaign.DiscountPercent,
            campaign.DrinkIds, await CampaignPoints(campaign, ct), campaign.Limit, campaign.IssuedCount, campaign.ExpiresAtUtc, campaign.Published, campaign.Stopped, campaign.Revision);
    private async Task<LoyaltyCardDto> CardDto(LoyaltyMembership member, CancellationToken ct) => (await CardDtos([member], ct)).Single();
    /// <summary>One set of queries for any number of cards. Every id comes from a row of the same business.</summary>
    private async Task<LoyaltyCardDto[]> CardDtos(LoyaltyMembership[] members, CancellationToken ct)
    {
        var programIds = members.Select(x => x.ProgramId).Distinct().ToArray();
        var programs = await db.Set<LoyaltyProgram>().AsNoTracking().Where(x => programIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var ruleIds = members.Select(x => x.RuleVersionId).Concat(programs.Values.Select(x => x.CurrentRuleVersionId).OfType<Guid>()).Distinct().ToArray();
        var scopes = (await db.Set<LoyaltyRulePoint>().AsNoTracking().Where(x => ruleIds.Contains(x.RuleVersionId)).OrderBy(x => x.PointId).ToArrayAsync(ct))
            .ToLookup(x => x.RuleVersionId, x => x.PointId);
        var rules = (await db.Set<LoyaltyRuleVersion>().AsNoTracking().Where(x => ruleIds.Contains(x.Id)).ToArrayAsync(ct))
            .ToDictionary(x => x.Id, x => Map(x, scopes[x.Id].ToArray()));
        var valid = await ValidPointIds(members.SelectMany(x => rules[x.RuleVersionId].PointIds).Distinct().ToArray(), ct);
        var expired = await ExpiredCards(members.Select(x => x.BusinessId).Distinct().ToArray(), members.Select(x => x.Id).ToArray(), Now, ct);
        return members.Select(member =>
        {
            var program = programs[member.ProgramId]; var rule = rules[member.RuleVersionId];
            var next = program.CurrentRuleVersionId is { } id && id != member.RuleVersionId ? rules[id] : null;
            return new LoyaltyCardDto(member.Id, member.BusinessId, member.ProgramId, program.Name, program.Status, expired.Contains(member.Id) ? 0 : member.Progress, rule, next,
                program.Status == LoyaltyProgramStatus.Active && rule.PointIds.Length > 0 && rule.PointIds.All(valid.Contains));
        }).ToArray();
    }
    private async Task<HashSet<Guid>> ValidPointIds(Guid[] pointIds, CancellationToken ct)
    {
        var points = await (from point in db.Set<LoyaltyPoint>() join business in db.Set<LoyaltyBusiness>() on point.BusinessId equals business.Id
            where pointIds.Contains(point.Id) && point.IsActive
            select new { point.Id, point.ShopId, point.OwnerBindingRevision, business.OwnerUserId }).ToArrayAsync(ct);
        var owners = (await shops.ReadOwnersAsync(points.Select(x => x.ShopId).ToArray(), ct)).ToDictionary(x => x.ShopId);
        return points.Where(x => owners.TryGetValue(x.ShopId, out var shop) && shop.OwnerUserId == x.OwnerUserId &&
            shop.OwnershipRevision == x.OwnerBindingRevision).Select(x => x.Id).ToHashSet();
    }
    internal async Task<LoyaltyPoint[]> ValidPoints(Guid businessId, Guid[] pointIds, CancellationToken ct, bool locked = false)
    {
        var business = await db.Set<LoyaltyBusiness>().AsNoTracking().SingleAsync(x => x.Id == businessId, ct);
        var points = await db.Set<LoyaltyPoint>().AsNoTracking().Where(x => x.BusinessId == businessId && pointIds.Contains(x.Id) && x.IsActive).ToArrayAsync(ct);
        var bindings = await shops.ReadAsync(business.OwnerUserId, points.Select(x => x.ShopId).ToArray(), locked, ct);
        return points.Where(p => bindings.Any(s => s.ShopId == p.ShopId && s.OwnershipRevision == p.OwnerBindingRevision)).ToArray();
    }
}
