using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;
namespace CoffeePeek.Shops.Persistance.Loyalty;

public sealed partial class LoyaltyAccessStore
{
    public async Task<LoyaltyWorkPoint[]> GetWorkAccessAsync(Guid actor, CancellationToken ct)
    {
        if (actor == Guid.Empty) throw new UnauthorizedException("Authentication required.");
        var grants = await db.Set<LoyaltyStaffGrant>().AsNoTracking().Where(x => x.UserId == actor && x.IsActive).ToArrayAsync(ct);
        var businesses = await db.Set<LoyaltyBusiness>().AsNoTracking().Where(x => x.OwnerUserId == actor ||
            grants.Select(g => g.BusinessId).Contains(x.Id)).ToArrayAsync(ct);
        var result = new List<LoyaltyWorkPoint>();
        foreach (var business in businesses)
        {
            var points = await db.Set<LoyaltyPoint>().AsNoTracking().Where(x => x.BusinessId == business.Id && x.IsActive).ToArrayAsync(ct);
            var bindings = await shops.ReadAsync(business.OwnerUserId, points.Select(x => x.ShopId).ToArray(), false, ct);
            var grant = grants.SingleOrDefault(x => x.BusinessId == business.Id);
            var scope = grant is null ? [] : await GrantPointsAsync(grant, ct);
            foreach (var point in points)
            {
                var binding = bindings.SingleOrDefault(b => b.ShopId == point.ShopId && b.OwnershipRevision == point.OwnerBindingRevision);
                if (binding is not null && (business.OwnerUserId == actor || scope.Contains(point.Id)))
                    result.Add(WorkPoint(business, point, grant, business.OwnerUserId == actor) with { DisplayName = binding.DisplayName });
            }
        }
        return result.OrderBy(x => x.BusinessId).ThenBy(x => x.PointId).ToArray();
    }

    public async Task<LoyaltyWorkPoint> RequirePointAsync(Guid actor, Guid businessId, Guid pointId, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("Work authorization must share the mutation transaction.");
        if (actor == Guid.Empty) throw new UnauthorizedException("Authentication required.");
        var business = await LockBusinessAsync(businessId, ct);
        await RequireScopeAsync(business, [pointId], true, ct);
        var point = await db.Set<LoyaltyPoint>().AsNoTracking().SingleAsync(x => x.BusinessId == businessId && x.Id == pointId, ct);
        var owner = business.OwnerUserId == actor;
        var grant = owner ? null : await db.Set<LoyaltyStaffGrant>().AsNoTracking().SingleOrDefaultAsync(x =>
            x.BusinessId == businessId && x.UserId == actor && x.IsActive, ct);
        if (!owner && (grant is null || !await db.Set<LoyaltyGrantPoint>().AnyAsync(x =>
            x.BusinessId == businessId && x.GrantId == grant.Id && x.PointId == pointId, ct)))
            throw new ForbiddenException("Work access changed.", "WORK_ACCESS_REVOKED");
        return WorkPoint(business, point, grant, owner);
    }

    private async Task<LoyaltyBusiness> LockBusinessAsync(Guid id, CancellationToken ct) =>
        await db.Set<LoyaltyBusiness>().FromSqlInterpolated($"SELECT * FROM \"LoyaltyBusinesses\" WHERE \"Id\" = {id} FOR UPDATE")
            .AsNoTracking().SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Business not found.", "RESOURCE_NOT_FOUND");

    private async Task RequireScopeAsync(LoyaltyBusiness business, Guid[] ids, bool locked, CancellationToken ct)
    {
        var points = await db.Set<LoyaltyPoint>().AsNoTracking().Where(x => x.BusinessId == business.Id && ids.Contains(x.Id) && x.IsActive).ToArrayAsync(ct);
        if (points.Length != ids.Length || points.Length == 0) throw new NotFoundException("Point not found.", "RESOURCE_NOT_FOUND");
        var bindings = await shops.ReadAsync(business.OwnerUserId, points.Select(x => x.ShopId).ToArray(), locked, ct);
        if (points.Any(p => !bindings.Any(b => b.ShopId == p.ShopId && b.OwnershipRevision == p.OwnerBindingRevision)))
            throw new ForbiddenException("Work access changed.", "WORK_ACCESS_REVOKED");
    }
    private Task<Guid[]> GrantPointsAsync(LoyaltyStaffGrant grant, CancellationToken ct) =>
        db.Set<LoyaltyGrantPoint>().Where(x => x.BusinessId == grant.BusinessId && x.GrantId == grant.Id)
            .Select(x => x.PointId).OrderBy(x => x).ToArrayAsync(ct);
    private static LoyaltyWorkPoint WorkPoint(LoyaltyBusiness business, LoyaltyPoint point, LoyaltyStaffGrant? grant, bool owner) =>
        new(business.Id, point.Id, point.ShopId, owner ? "Owner" : "Staff", owner ? null : grant!.Id, owner ? point.OwnerBindingRevision : grant!.Revision,
            owner ? ["quote", "confirm", "manage-program", "manage-staff", "correct", "paper-transfer"] : ["quote", "confirm"]);
}
