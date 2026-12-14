using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;
namespace CoffeePeek.Shops.Persistance.Loyalty;
public sealed partial class LoyaltyProgramStore
{
    public Task<LoyaltyCampaignDto> CreateCampaignAsync(CreateLoyaltyCampaignCommand command, CancellationToken ct)
    {
        var terms = Normalize(command.Terms);
        return OwnerCommand(command.ActorId, command.BusinessId, command.RequestId, "CreateCampaign", new { command.ProgramId, terms }, async () =>
        {
            var program = await ProgramAsync(command.BusinessId, command.ProgramId, ct);
            await CampaignScopeAsync(program, terms, ct);
            var campaign = new LoyaltyCampaign(command.BusinessId, program.Id, terms.Name, terms.Kind, terms.DiscountPercent,
                terms.DrinkIds, terms.Limit, terms.ExpiresAtUtc, Now);
            db.Add(campaign); db.AddRange(terms.PointIds.Select(id => new LoyaltyCampaignPoint(command.BusinessId, campaign.Id, id)));
            await db.SaveChangesAsync(ct); return await CampaignDto(campaign, ct);
        }, ct);
    }
    public Task<LoyaltyCampaignDto> EditCampaignAsync(EditLoyaltyCampaignCommand command, CancellationToken ct)
    {
        var terms = Normalize(command.Terms);
        return OwnerCommand(command.ActorId, command.BusinessId, command.RequestId, "EditCampaign", new { command.CampaignId, command.ExpectedRevision, terms }, async () =>
        {
            var campaign = await CampaignAsync(command.BusinessId, command.CampaignId, ct);
            await CampaignScopeAsync(await ProgramAsync(command.BusinessId, campaign.ProgramId, ct), terms, ct);
            campaign.Edit(terms.Name, terms.Kind, terms.DiscountPercent, terms.DrinkIds, terms.Limit, terms.ExpiresAtUtc, command.ExpectedRevision, Now);
            var old = await db.Set<LoyaltyCampaignPoint>().Where(x => x.BusinessId == command.BusinessId && x.CampaignId == campaign.Id).ToArrayAsync(ct);
            db.RemoveRange(old); await db.SaveChangesAsync(ct);
            db.AddRange(terms.PointIds.Select(id => new LoyaltyCampaignPoint(command.BusinessId, campaign.Id, id)));
            await db.SaveChangesAsync(ct); return await CampaignDto(campaign, ct);
        }, ct);
    }
    public Task<LoyaltyCampaignDto> PublishCampaignAsync(PublishLoyaltyCampaignCommand command, CancellationToken ct) =>
        OwnerCommand(command.ActorId, command.BusinessId, command.RequestId, "PublishCampaign", new { command.CampaignId, command.ExpectedRevision }, async () =>
        {
            var campaign = await CampaignAsync(command.BusinessId, command.CampaignId, ct);
            var points = await CampaignPoints(campaign, ct);
            await CampaignScopeAsync(await ProgramAsync(command.BusinessId, campaign.ProgramId, ct),
                new(campaign.Name, campaign.Kind, campaign.DiscountPercent, campaign.DrinkIds, points, campaign.Limit, campaign.ExpiresAtUtc), ct);
            campaign.Publish(command.ExpectedRevision, Now);
            await db.SaveChangesAsync(ct); return await CampaignDto(campaign, ct);
        }, ct);
    public Task<LoyaltyCampaignDto> StopCampaignAsync(StopLoyaltyCampaignCommand command, CancellationToken ct) =>
        OwnerCommand(command.ActorId, command.BusinessId, command.RequestId, "StopCampaign", new { command.CampaignId, command.ExpectedRevision }, async () =>
        {
            var campaign = await CampaignAsync(command.BusinessId, command.CampaignId, ct);
            campaign.StopIssuance(command.ExpectedRevision);
            await db.SaveChangesAsync(ct); return await CampaignDto(campaign, ct);
        }, ct);
    private async Task CampaignScopeAsync(LoyaltyProgram program, LoyaltyCampaignInput terms, CancellationToken ct)
    {
        if (program.CurrentRuleVersionId is null || program.Status is LoyaltyProgramStatus.Draft or LoyaltyProgramStatus.Closed or LoyaltyProgramStatus.Closing)
            throw new ConflictException("Publish an available program first.", "RULES_CHANGED");
        if (terms.ExpiresAtUtc.Kind != DateTimeKind.Utc || terms.ExpiresAtUtc <= Now) throw new ValidationException("Campaign expiry must be in the future, in UTC.");
        await ScopeAsync(program.BusinessId, terms.PointIds, ct);
        var allowed = await db.Set<LoyaltyRulePoint>().Where(x => x.BusinessId == program.BusinessId && x.RuleVersionId == program.CurrentRuleVersionId).Select(x => x.PointId).ToArrayAsync(ct);
        if (terms.PointIds.Any(x => !allowed.Contains(x))) throw new ValidationException("Select participating program points.");
        await drinks.RequireActiveAsync(terms.DrinkIds, ct);
    }
}
