using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;
namespace CoffeePeek.Shops.Persistance.Loyalty;
public sealed partial class LoyaltyProgramStore
{
    public async Task<LoyaltyPublicProgramDto> GetPublicAsync(GetPublicLoyaltyProgramQuery query, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var now = Now;
        var programs = db.Set<LoyaltyProgram>().AsNoTracking().Where(x => x.Status == LoyaltyProgramStatus.Active || x.Status == LoyaltyProgramStatus.Paused);
        Guid? shopId = null;
        if (query.ProgramId is { } id) programs = programs.Where(x => x.Id == id);
        else
        {
            if (string.IsNullOrWhiteSpace(query.ShopSlug) || query.ShopSlug.Length > 100) throw Missing();
            shopId = await directory.ResolveSlugAsync(query.ShopSlug, ct) ?? throw Missing();
            programs = programs.Where(p => db.Set<LoyaltyPoint>().Any(point => point.BusinessId == p.BusinessId && point.ShopId == shopId && point.IsActive &&
                (db.Set<LoyaltyRulePoint>().Any(scope => scope.BusinessId == p.BusinessId && scope.RuleVersionId == p.CurrentRuleVersionId && scope.PointId == point.Id) ||
                 db.Set<LoyaltyCampaignPoint>().Any(scope => scope.BusinessId == p.BusinessId && scope.PointId == point.Id &&
                    db.Set<LoyaltyCampaign>().Any(c => c.BusinessId == p.BusinessId && c.Id == scope.CampaignId && c.ProgramId == p.Id && c.Published && !c.Stopped && c.ExpiresAtUtc > now)))));
        }
        var program = await programs.SingleOrDefaultAsync(ct) ?? throw Missing();
        var rule = await RuleDto(program.BusinessId, program.CurrentRuleVersionId!.Value, ct);
        RequireRegisterBenefit(rule);
        var points = await ValidPoints(program.BusinessId, rule.PointIds, ct);
        if (points.Length == 0 || points.Length != rule.PointIds.Length) throw Missing();
        var campaigns = await db.Set<LoyaltyCampaign>().AsNoTracking().Where(x => x.BusinessId == program.BusinessId && x.ProgramId == program.Id &&
            x.Published && !x.Stopped && x.ExpiresAtUtc > now).OrderByDescending(x => x.CreatedAtUtc).ThenBy(x => x.Id).Take(100).ToArrayAsync(ct);
        var summaries = new List<LoyaltyPublicCampaignDto>();
        var allPoints = points.ToList();
        foreach (var campaign in campaigns)
        {
            var ids = await CampaignPoints(campaign, ct);
            var scope = await ValidPoints(program.BusinessId, ids, ct);
            if (ids.Length == 0 || ids.Length != scope.Length) continue;
            summaries.Add(new(campaign.Id, campaign.Name, campaign.Kind, campaign.DiscountPercent, campaign.DrinkIds, ids, campaign.ExpiresAtUtc));
            allPoints.AddRange(scope);
        }
        var publicPoints = allPoints.DistinctBy(x => x.Id).ToArray();
        if (shopId.HasValue && !publicPoints.Any(p => p.ShopId == shopId.Value)) throw Missing();
        var info = await directory.ReadPublicAsync(publicPoints.Select(x => x.ShopId).ToArray(), ct);
        if (info.Length != publicPoints.Length) throw Missing();
        var result = new LoyaltyPublicProgramDto(program.Id, program.BusinessId, program.Name, program.Status, rule,
            publicPoints.Select(p => { var shop = info.Single(x => x.ShopId == p.ShopId); return new LoyaltyPublicPointDto(p.Id, p.ShopId, shop.Name, shop.Slug); }).ToArray(),
            summaries.ToArray(), now);
        await tx.CommitAsync(ct);
        return result;
    }
    // Released apps describe every program as "stamps, then a gift", so they must not see other benefits.
    private static void RequireRegisterBenefit(LoyaltyRuleDto rule)
    {
        if (rule.BenefitKind != LoyaltyBenefitKind.FreeDrink) throw Missing();
    }
    public async Task<LoyaltyOwnerProgramDto> GetOwnerProgramAsync(GetOwnerLoyaltyProgramQuery query, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        await OwnerAsync(query.ActorId, query.BusinessId, ct, LoyaltyBusinessLock.None);
        var result = await OwnerProgramDto(await ProgramAsync(query.BusinessId, query.ProgramId, ct), ct);
        await tx.CommitAsync(ct); return result;
    }
    public async Task<LoyaltyCampaignDto> GetOwnerCampaignAsync(GetOwnerLoyaltyCampaignQuery query, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        await OwnerAsync(query.ActorId, query.BusinessId, ct, LoyaltyBusinessLock.None);
        var result = await CampaignDto(await CampaignAsync(query.BusinessId, query.CampaignId, ct), ct);
        await tx.CommitAsync(ct); return result;
    }
}
