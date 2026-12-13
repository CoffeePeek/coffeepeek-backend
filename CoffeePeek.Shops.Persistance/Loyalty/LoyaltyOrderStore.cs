using System.Text.Json;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Loyalty;

/// <summary>One staff order transaction boundary. No public controller or independent credit command.</summary>
public sealed partial class LoyaltyOrderStore(ShopsDbContext db, LoyaltyProgramStore programs,
    LoyaltyPresentationStore presentations, ILoyaltyDrinkEligibility drinks, LoyaltyOrderLimits limits, TimeProvider clock)
    : ILoyaltyOrderStore
{
    // Root-level cardAfter / rewardRulesByCycle are consumed by historical BE-04 projections.
    private sealed record Snapshot(LoyaltyQuote Quote, Guid? GrantId, long AccessRevision, long MembershipRevision,
        CouponHold? Hold = null, bool PausedRedemption = false)
    {
        public LoyaltyCardAfterDto CardAfter => Quote.Plan.CardAfter;
        public Dictionary<int, Guid> RewardRulesByCycle => Quote.Plan.RewardRulesByCycle;
    }

    private DateTime Now
    {
        get
        {
            var now = clock.GetUtcNow().UtcDateTime;
            return now.AddTicks(-(now.Ticks % 10));
        }
    }

    private static NotFoundException Missing() => new("Order not found.", "RESOURCE_NOT_FOUND");
    private static ConflictException Conflict() => new("Order identity or basket changed.", "IDEMPOTENCY_CONFLICT");
    private static ValidationException Invalid() => new("Invalid order input.", "INVALID_REQUEST");

    private async Task<LoyaltyMembership> LockCard(Guid business, Guid card, CancellationToken ct) =>
        await db.Set<LoyaltyMembership>().FromSqlInterpolated(
            $"SELECT * FROM \"LoyaltyMemberships\" WHERE \"BusinessId\" = {business} AND \"Id\" = {card} FOR UPDATE")
            .AsNoTracking().SingleOrDefaultAsync(ct) ?? throw Missing();

    private async Task<Snapshot> ReadSnapshot(LoyaltyOrder order, LoyaltyWorkPoint access, CancellationToken ct)
    {
        if (order.ActorId == Guid.Empty || order.BusinessId != access.BusinessId || order.PointId != access.PointId) throw Missing();
        var payload = await db.Set<LoyaltyOrderSnapshot>()
            .Where(x => x.BusinessId == order.BusinessId && x.OrderId == order.Id)
            .Select(x => x.PayloadJson).SingleOrDefaultAsync(ct) ?? throw Missing();
        var snapshot = JsonSerializer.Deserialize<Snapshot>(payload, JsonSerializerOptions.Web);
        if (snapshot?.Quote?.OrderId != order.Id || snapshot.Quote.PointId != order.PointId ||
            snapshot.Hold?.CouponId != order.SelectedCouponId || snapshot.Quote.ExistingCoupon?.CouponId != order.SelectedCouponId ||
            snapshot.Hold != null && snapshot.Quote.Plan.AppliedCycle != null) throw Missing();
        if (access.GrantId != snapshot.GrantId || access.AccessRevision != snapshot.AccessRevision)
            throw new ForbiddenException("The original work grant changed.", "WORK_ACCESS_REVOKED");
        return snapshot;
    }

    private async Task SaveReceipt<T>(LoyaltyOrder order, Guid request, string operation, string hash, T value, CancellationToken ct)
    {
        db.Add(new LoyaltyOperationReceipt(order.BusinessId, order.ActorId, request, operation, hash,
            JsonSerializer.Serialize(value, JsonSerializerOptions.Web), Now));
        await db.SaveChangesAsync(ct);
    }

    private async Task<bool> IsActive(LoyaltyMembership member, CancellationToken ct) =>
        await db.Set<LoyaltyProgram>().AnyAsync(x => x.BusinessId == member.BusinessId && x.Id == member.ProgramId &&
            x.Status == LoyaltyProgramStatus.Active, ct);
}
