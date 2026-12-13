using System.Text.Json;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Loyalty;

public sealed partial class LoyaltyPresentationStore
{
    public async Task<LoyaltyOrderOutcomeDto> OutcomeAsync(GetLoyaltyOrderQuery query, CancellationToken ct)
    {
        Actor(query.ActorId);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var orders = db.Set<LoyaltyOrder>().AsNoTracking().Where(x => x.Id == query.OrderId);
        if (!query.Work)
            orders = orders.Where(x => db.Set<LoyaltyMembership>().Any(m =>
                m.BusinessId == x.BusinessId && m.Id == x.MembershipId && m.UserId == query.ActorId));

        var scope = await orders.Select(x => new { x.BusinessId, x.PointId, x.ActorId }).SingleOrDefaultAsync(ct) ?? throw Missing();
        if (query.Work)
        {
            var access = await work.RequirePointAsync(query.ActorId, scope.BusinessId, scope.PointId, ct);
            if (scope.ActorId != query.ActorId && access.Role != "Owner") throw Missing();
        }
        else await programs.BusinessAsync(scope.BusinessId, ct);

        var order = await orders.SingleOrDefaultAsync(ct) ?? throw Missing();
        var result = await ProjectAsync(order, ct);
        await tx.CommitAsync(ct);
        return result;
    }

    internal async Task<LoyaltyOrderOutcomeDto> ProjectAsync(LoyaltyOrder order, CancellationToken ct)
    {
        var now = Now;
        var state = order.State == LoyaltyOrderState.Reserved && order.ExpiresAtUtc <= now ? LoyaltyOrderState.Expired : order.State;
        var reviewId = state == LoyaltyOrderState.ReviewRequired ? await db.Set<LoyaltyReviewCase>()
            .Where(x => x.BusinessId == order.BusinessId && x.OrderId == order.Id && !x.Resolved)
            .Select(x => (Guid?)x.Id).SingleOrDefaultAsync(ct) : null;
        return state == LoyaltyOrderState.Committed ? await Committed(order, now, ct)
            : new LoyaltyOrderOutcomeDto(order.Id, state.ToString(), now, order.ExpiresAtUtc, [], null, [], null, reviewId,
                state == LoyaltyOrderState.Expired ? "QUOTE_EXPIRED" : null);
    }

    private async Task<LoyaltyOrderOutcomeDto> Committed(LoyaltyOrder order, DateTime now, CancellationToken ct)
    {
        var entries = await db.Set<LoyaltyLedgerEntry>().Where(x => x.BusinessId == order.BusinessId &&
            x.OrderId == order.Id && x.MembershipId == order.MembershipId && x.OriginEntryId == null)
            .OrderBy(x => x.Id).Select(x => new { x.Id, x.Kind, x.CouponId }).ToArrayAsync(ct);
        var rewards = entries.Where(x => x.Kind == LoyaltyLedgerKind.RewardIssued && x.CouponId.HasValue)
            .Select(x => x.CouponId!.Value).ToArray();
        var redeemed = entries.Where(x => x.Kind == LoyaltyLedgerKind.CouponRedeemed).Select(x => x.CouponId).SingleOrDefault();
        var json = await db.Set<LoyaltyOrderSnapshot>().Where(x => x.BusinessId == order.BusinessId && x.OrderId == order.Id)
            .Select(x => x.PayloadJson).SingleOrDefaultAsync(ct);
        // Never reconstruct a historical balance from the current wallet or return the raw snapshot.
        using var snapshot = JsonDocument.Parse(json ?? "{}");
        var card = snapshot.RootElement.TryGetProperty("cardAfter", out var value)
            ? value.Deserialize<LoyaltyCardAfterDto>(JsonSerializerOptions.Web) : null;
        return new(order.Id, order.State.ToString(), now, order.ExpiresAtUtc, entries.Select(x => x.Id).ToArray(),
            card, rewards, redeemed, null, null);
    }
}
