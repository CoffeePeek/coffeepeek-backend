using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;
namespace CoffeePeek.Shops.Persistance.Loyalty;
public sealed partial class LoyaltyProgramStore
{
    public Task<LoyaltyOwnerProgramDto> CreateProgramAsync(CreateLoyaltyProgramCommand command, CancellationToken ct)
    {
        var rules = Normalize(command.Rules);
        return OwnerCommand(command.ActorId, command.BusinessId, command.RequestId, "CreateProgram", rules, async () =>
        {
            var program = new LoyaltyProgram(command.BusinessId, rules.Name, Now);
            var draft = Draft(command.BusinessId, program.Id, rules);
            await ValidateDraftAsync(draft, ct);
            db.AddRange(program, draft); await db.SaveChangesAsync(ct);
            return await OwnerProgramDto(program, ct);
        }, ct);
    }
    public Task<LoyaltyOwnerProgramDto> SaveDraftAsync(SaveLoyaltyProgramDraftCommand command, CancellationToken ct)
    {
        var rules = Normalize(command.Rules);
        return OwnerCommand(command.ActorId, command.BusinessId, command.RequestId, "SaveProgramDraft",
            new { command.ProgramId, command.ExpectedRevision, rules }, async () =>
        {
            var program = await ProgramAsync(command.BusinessId, command.ProgramId, ct);
            var next = Draft(command.BusinessId, program.Id, rules);
            await ValidateDraftAsync(next, ct);
            var draft = await db.Set<LoyaltyProgramDraft>().SingleAsync(x => x.BusinessId == command.BusinessId && x.ProgramId == program.Id, ct);
            program.TouchDraft(command.ExpectedRevision); draft.Replace(next);
            await db.SaveChangesAsync(ct); return await OwnerProgramDto(program, ct);
        }, ct);
    }
    public Task<LoyaltyOwnerProgramDto> PublishProgramAsync(PublishLoyaltyProgramCommand command, CancellationToken ct) =>
        OwnerCommand(command.ActorId, command.BusinessId, command.RequestId, "PublishProgram", new { command.ProgramId, command.ExpectedRevision }, async () =>
        {
            var program = await ProgramAsync(command.BusinessId, command.ProgramId, ct);
            var draft = await db.Set<LoyaltyProgramDraft>().SingleAsync(x => x.BusinessId == command.BusinessId && x.ProgramId == program.Id, ct);
            await ValidateDraftAsync(draft, ct);
            if (await db.Set<LoyaltyProgram>().AnyAsync(x => x.BusinessId == command.BusinessId && x.Id != program.Id &&
                (x.Status == LoyaltyProgramStatus.Active || x.Status == LoyaltyProgramStatus.Paused || x.Status == LoyaltyProgramStatus.Closing), ct))
                throw new ConflictException("One live program per business is allowed.", "RULES_CHANGED");
            var number = (await db.Set<LoyaltyRuleVersion>().Where(x => x.BusinessId == command.BusinessId && x.ProgramId == program.Id).Select(x => (int?)x.Number).MaxAsync(ct) ?? 0) + 1;
            var rule = new LoyaltyRuleVersion(command.BusinessId, program.Id, number, draft.Threshold, draft.EligibleDrinkIds,
                draft.RewardDrinkIds, draft.DiscountedAccrual, draft.RewardValidityDays, Now, draft.GuestTerms());
            db.Add(rule); db.AddRange(draft.PointIds.Select(id => new LoyaltyRulePoint(command.BusinessId, rule.Id, id)));
            await db.SaveChangesAsync(ct);
            program.Publish(rule, draft.Name, command.ExpectedRevision);
            await db.SaveChangesAsync(ct); return await OwnerProgramDto(program, ct);
        }, ct);
    public Task<LoyaltyOwnerProgramDto> PauseProgramAsync(PauseLoyaltyProgramCommand command, CancellationToken ct) =>
        OwnerCommand(command.ActorId, command.BusinessId, command.RequestId, "PauseProgram", new { command.ProgramId, command.ExpectedRevision, command.Pause }, async () =>
        {
            var program = await ProgramAsync(command.BusinessId, command.ProgramId, ct);
            program.SetPaused(command.Pause, command.ExpectedRevision);
            await db.SaveChangesAsync(ct); return await OwnerProgramDto(program, ct);
        }, ct);
    private async Task ValidateDraftAsync(LoyaltyProgramDraft draft, CancellationToken ct)
    {
        await ScopeAsync(draft.BusinessId, draft.PointIds, ct);
        await drinks.RequireActiveAsync(draft.EligibleDrinkIds.Concat(draft.RewardDrinkIds).Distinct().OrderBy(x => x).ToArray(), ct);
    }
}
