using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;
namespace CoffeePeek.Shops.Persistance.Loyalty;
public sealed partial class LoyaltyAccessStore
{
    public async Task<LoyaltyStaffAccessDto> GetStaffAsync(Guid actor, Guid businessId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var business = await LockBusinessAsync(businessId, ct);
        RequireOwner(business, actor);
        var pointIds = await db.Set<LoyaltyPoint>().Where(x => x.BusinessId == businessId && x.IsActive).Select(x => x.Id).ToArrayAsync(ct);
        await RequireScopeAsync(business, pointIds, true, ct);
        var invitations = await db.Set<LoyaltyStaffInvitation>().AsNoTracking().Where(x => x.BusinessId == businessId).OrderByDescending(x => x.CreatedAtUtc).ToArrayAsync(ct);
        var scopes = await db.Set<LoyaltyInvitationPoint>().AsNoTracking().Where(x => x.BusinessId == businessId).ToArrayAsync(ct);
        var grants = await db.Set<LoyaltyStaffGrant>().AsNoTracking().Where(x => x.BusinessId == businessId).OrderByDescending(x => x.CreatedAtUtc).ToArrayAsync(ct);
        var grantScopes = await db.Set<LoyaltyGrantPoint>().AsNoTracking().Where(x => x.BusinessId == businessId).ToArrayAsync(ct);
        var result = new LoyaltyStaffAccessDto(invitations.Select(i => new LoyaltyInvitationSummary(i.Id, i.RecipientUserId,
            scopes.Where(s => s.InvitationId == i.Id).Select(s => s.PointId).OrderBy(x => x).ToArray(), i.ExpiresAtUtc, i.AcceptedAtUtc, i.CancelledAtUtc)).ToArray(),
            grants.Select(g => Grant(g, grantScopes.Where(s => s.GrantId == g.Id).Select(s => s.PointId).OrderBy(x => x).ToArray())).ToArray());
        await tx.CommitAsync(ct);
        return result;
    }
}
