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
        return new(rule.Id, rule.Number, rule.Threshold, rule.EligibleDrinkIds, rule.RewardDrinkIds, points, rule.DiscountedAccrual, rule.RewardValidityDays,
            rule.BenefitKind, rule.DiscountPercent, rule.StampIntervalHours, rule.PrintedQrStamps, rule.StampValidityDays);
    }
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
    private async Task<LoyaltyCardDto> CardDto(LoyaltyMembership member, CancellationToken ct)
    {
        var program = await db.Set<LoyaltyProgram>().AsNoTracking().SingleAsync(x => x.BusinessId == member.BusinessId && x.Id == member.ProgramId, ct);
        var rule = await RuleDto(member.BusinessId, member.RuleVersionId, ct);
        var next = program.CurrentRuleVersionId is { } id && id != member.RuleVersionId ? await RuleDto(member.BusinessId, id, ct) : null;
        var progress = (await ExpiredCards(member.BusinessId, [member.Id], Now, ct)).Count > 0 ? 0 : member.Progress;
        return new(member.Id, member.BusinessId, member.ProgramId, program.Name, program.Status, progress, rule, next,
            program.Status == LoyaltyProgramStatus.Active && (await ValidPoints(member.BusinessId, rule.PointIds, ct)).Length == rule.PointIds.Length && rule.PointIds.Length > 0);
    }
    internal async Task<LoyaltyPoint[]> ValidPoints(Guid businessId, Guid[] pointIds, CancellationToken ct, bool locked = false)
    {
        var business = await db.Set<LoyaltyBusiness>().AsNoTracking().SingleAsync(x => x.Id == businessId, ct);
        var points = await db.Set<LoyaltyPoint>().AsNoTracking().Where(x => x.BusinessId == businessId && pointIds.Contains(x.Id) && x.IsActive).ToArrayAsync(ct);
        var bindings = await shops.ReadAsync(business.OwnerUserId, points.Select(x => x.ShopId).ToArray(), locked, ct);
        return points.Where(p => bindings.Any(s => s.ShopId == p.ShopId && s.OwnershipRevision == p.OwnerBindingRevision)).ToArray();
    }
}
