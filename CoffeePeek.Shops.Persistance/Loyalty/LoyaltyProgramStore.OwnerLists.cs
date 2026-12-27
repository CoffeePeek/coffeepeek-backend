using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;
namespace CoffeePeek.Shops.Persistance.Loyalty;
public sealed partial class LoyaltyProgramStore
{
    public async Task<LoyaltyPage<LoyaltyBusinessDto>> GetOwnerBusinessesAsync(GetOwnerLoyaltyBusinessesQuery query, CancellationToken ct)
    {
        PageIdentity(query.ActorId, query.Limit);
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        const string scope = "owner-businesses";
        var cursor = pages.Decode(query.Cursor, query.ActorId, scope);
        var rows = db.Set<LoyaltyBusiness>().AsNoTracking().Where(x => x.OwnerUserId == query.ActorId);
        if (cursor is not null) rows = rows.Where(x => EF.Functions.LessThan(ValueTuple.Create(x.CreatedAtUtc, x.Id), ValueTuple.Create(cursor.CreatedAtUtc, cursor.Id)));
        var found = await rows.OrderByDescending(x => x.CreatedAtUtc).ThenByDescending(x => x.Id).Take(query.Limit + 1).ToArrayAsync(ct);
        var selected = found.Take(query.Limit).ToArray(); var items = new List<LoyaltyBusinessDto>();
        foreach (var business in selected)
        {
            var points = await db.Set<LoyaltyPoint>().AsNoTracking().Where(x => x.BusinessId == business.Id && x.IsActive).OrderBy(x => x.Id).ToArrayAsync(ct);
            var valid = await ValidPoints(business.Id, points.Select(x => x.Id).ToArray(), ct);
            if (valid.Length > 0 && valid.Length == points.Length)
                items.Add(new(business.Id, business.Name, points.Select(x => x.Id).ToArray(), points.Select(x => x.ShopId).ToArray()));
        }
        var last = selected.LastOrDefault();
        var next = found.Length > query.Limit && last is not null ? pages.Encode(new(query.ActorId, scope, last.CreatedAtUtc, 0, last.Id)) : null;
        await tx.CommitAsync(ct); return new(items.ToArray(), next, Now);
    }
    public async Task<LoyaltyPage<LoyaltyProgramSummary>> GetOwnerProgramsAsync(GetOwnerLoyaltyProgramsQuery query, CancellationToken ct)
    {
        PageIdentity(query.ActorId, query.Limit);
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        await OwnerAsync(query.ActorId, query.BusinessId, ct, LoyaltyBusinessLock.None);
        var scope = "owner-programs:" + query.BusinessId; var cursor = pages.Decode(query.Cursor, query.ActorId, scope);
        var rows = db.Set<LoyaltyProgram>().AsNoTracking().Where(x => x.BusinessId == query.BusinessId);
        if (cursor is not null) rows = rows.Where(x => EF.Functions.LessThan(ValueTuple.Create(x.CreatedAtUtc, x.Id), ValueTuple.Create(cursor.CreatedAtUtc, cursor.Id)));
        var found = await rows.OrderByDescending(x => x.CreatedAtUtc).ThenByDescending(x => x.Id).Take(query.Limit + 1).ToArrayAsync(ct);
        var selected = found.Take(query.Limit).ToArray(); var ids = selected.Select(x => x.Id).ToArray();
        var drafts = await db.Set<LoyaltyProgramDraft>().AsNoTracking().Where(x => x.BusinessId == query.BusinessId && ids.Contains(x.ProgramId)).ToArrayAsync(ct);
        var last = selected.LastOrDefault();
        var next = found.Length > query.Limit && last is not null ? pages.Encode(new(query.ActorId, scope, last.CreatedAtUtc, 0, last.Id)) : null;
        var result = new LoyaltyPage<LoyaltyProgramSummary>(selected.Select(x => new LoyaltyProgramSummary(x.Id, x.Name, drafts.SingleOrDefault(d => d.ProgramId == x.Id)?.Name, x.Status, x.Revision)).ToArray(), next, Now);
        await tx.CommitAsync(ct); return result;
    }
    public async Task<LoyaltyPage<LoyaltyCampaignDto>> GetOwnerCampaignsAsync(GetOwnerLoyaltyCampaignsQuery query, CancellationToken ct)
    {
        PageIdentity(query.ActorId, query.Limit);
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        await OwnerAsync(query.ActorId, query.BusinessId, ct, LoyaltyBusinessLock.None); await ProgramAsync(query.BusinessId, query.ProgramId, ct);
        var scope = "owner-campaigns:" + query.ProgramId; var cursor = pages.Decode(query.Cursor, query.ActorId, scope);
        var rows = db.Set<LoyaltyCampaign>().AsNoTracking().Where(x => x.BusinessId == query.BusinessId && x.ProgramId == query.ProgramId);
        if (cursor is not null) rows = rows.Where(x => EF.Functions.LessThan(ValueTuple.Create(x.CreatedAtUtc, x.Id), ValueTuple.Create(cursor.CreatedAtUtc, cursor.Id)));
        var found = await rows.OrderByDescending(x => x.CreatedAtUtc).ThenByDescending(x => x.Id).Take(query.Limit + 1).ToArrayAsync(ct);
        var selected = found.Take(query.Limit).ToArray(); var items = new List<LoyaltyCampaignDto>();
        foreach (var campaign in selected) items.Add(await CampaignDto(campaign, ct));
        var last = selected.LastOrDefault();
        var next = found.Length > query.Limit && last is not null ? pages.Encode(new(query.ActorId, scope, last.CreatedAtUtc, 0, last.Id)) : null;
        await tx.CommitAsync(ct); return new(items.ToArray(), next, Now);
    }
}
