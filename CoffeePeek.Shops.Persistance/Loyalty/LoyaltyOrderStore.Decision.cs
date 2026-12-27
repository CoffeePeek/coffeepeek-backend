using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Loyalty;

public sealed partial class LoyaltyOrderStore
{
    public Task<LoyaltyOrderOutcomeDto> ConfirmAsync(LoyaltyOrderDecision decision, bool paymentConfirmed, CancellationToken ct) =>
        paymentConfirmed ? DecideAsync(decision, true, ct) : throw Invalid();

    public Task<LoyaltyOrderOutcomeDto> CancelAsync(LoyaltyOrderDecision decision, CancellationToken ct) =>
        DecideAsync(decision, false, ct);

    private async Task<LoyaltyOrderOutcomeDto> DecideAsync(LoyaltyOrderDecision input, bool paid, CancellationToken ct)
    {
        if (input.RequestId == Guid.Empty || input.OrderId == Guid.Empty || input.QuoteId == Guid.Empty ||
            (paid && input.QuoteId is null) || input.QuoteRevision <= 0)
            throw Invalid();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LoyaltyPersonLock.LockAsync(db, ct, input.ActorId);
        var orders = db.Set<LoyaltyOrder>().AsNoTracking().Where(x => x.Id == input.OrderId && x.ActorId == input.ActorId);
        var point = await orders.Select(x => (Guid?)x.PointId).SingleOrDefaultAsync(ct) ?? throw Missing();
        var access = await presentations.RequireWorkAsync(input.ActorId, point, ct);
        var order = await orders.SingleOrDefaultAsync(ct) ?? throw Missing();
        var snapshot = await ReadSnapshot(order, access, ct);
        // P-03 cancellation supplies only the revision. Resolve the immutable quote under
        // the same work-scope lock as confirmation; never look it up before authorization.
        if (input.QuoteRevision != order.QuoteRevision || input.QuoteRevision != snapshot.Quote.QuoteRevision ||
            (input.QuoteId.HasValue && snapshot.Quote.QuoteId != input.QuoteId)) throw Conflict();
        var operation = paid ? "Confirm" : "Cancel";
        var hash = LoyaltyProgramStore.Hash(new { input.OrderId, snapshot.Quote.QuoteId, input.QuoteRevision });
        var receipt = await programs.ReceiptAsync<LoyaltyOrderOutcomeDto>(input.ActorId, order.BusinessId,
            input.RequestId, operation, hash, ct);
        if (receipt != null)
        {
            await tx.CommitAsync(ct);
            return receipt;
        }

        if (order.State is not (LoyaltyOrderState.Committed or LoyaltyOrderState.ReviewRequired))
        {
            var member = await LockCard(order.BusinessId, order.MembershipId, ct);
            var payable = paid && await IsPayable(order, member, snapshot, ct);
            var now = Now;
            var expired = order.ExpiresAtUtc <= now;
            if (paid && (expired || order.State != LoyaltyOrderState.Reserved || !payable))
            {
                db.Add(new LoyaltyReviewCase(order.BusinessId, order.Id, order.ActorId,
                    expired ? "QUOTE_EXPIRED" : "RULES_CHANGED", now));
                await Transition(order, LoyaltyOrderState.ReviewRequired, ct);
            }
            else if (paid)
            {
                if (snapshot.Hold != null) await Redeem(order, snapshot.Hold, now, ct);
                if (snapshot.Quote.Plan.NormalizedLines.Any(line => line.StampUnits > 0))
                    await Apply(order, member, snapshot.Quote, now, ct);
                await Transition(order, LoyaltyOrderState.Committed, ct);
            }
            else if (order.State == LoyaltyOrderState.Reserved)
                await Transition(order, expired ? LoyaltyOrderState.Expired : LoyaltyOrderState.Cancelled, ct);
            await db.SaveChangesAsync(ct);
            order = await orders.SingleAsync(ct);
        }
        var result = await presentations.ProjectAsync(order, ct);
        await SaveReceipt(order, input.RequestId, operation, hash, result, ct);
        await tx.CommitAsync(ct);
        return result;
    }

    private async Task Transition(LoyaltyOrder order, LoyaltyOrderState state, CancellationToken ct)
    {
        var changed = await db.Set<LoyaltyOrder>().Where(x => x.BusinessId == order.BusinessId && x.Id == order.Id &&
            x.State == order.State && x.Revision == order.Revision).ExecuteUpdateAsync(set => set
                .SetProperty(x => x.State, state).SetProperty(x => x.Revision, x => x.Revision + 1), ct);
        if (changed != 1) throw Conflict();
    }

    private async Task Apply(LoyaltyOrder order, LoyaltyMembership member, LoyaltyQuote quote, DateTime now, CancellationToken ct)
    {
        var plan = quote.Plan;
        var after = plan.CardAfter;
        var changed = await db.Set<LoyaltyMembership>().Where(x => x.BusinessId == member.BusinessId && x.Id == member.Id &&
            x.Revision == member.Revision && x.Progress == plan.StampsBefore).ExecuteUpdateAsync(set => set
                .SetProperty(x => x.RuleVersionId, after.RuleVersionId).SetProperty(x => x.Threshold, after.Threshold)
                .SetProperty(x => x.Progress, after.Progress).SetProperty(x => x.Revision, x => x.Revision + 1), ct);
        if (changed != 1) throw Conflict();

        Entry(LoyaltyLedgerKind.StampCredit, plan.NormalizedLines.Sum(line => line.StampUnits));
        foreach (var (cycle, version) in plan.RewardRulesByCycle.OrderBy(pair => pair.Key))
        {
            var rule = quote.RuleSnapshots.Single(x => x.RuleVersionId == version);
            var applied = plan.AppliedCycle == cycle;
            var gift = LoyaltyCoupon.ForCompletedCycle(member, order.Id, cycle, rule.RewardDrinkIds, rule.RewardValidityDays, applied, now);
            db.Add(gift);
            Entry(LoyaltyLedgerKind.StampDebit, -rule.Threshold, gift.Id);
            Entry(LoyaltyLedgerKind.RewardIssued, 0, gift.Id);
            if (applied) Entry(LoyaltyLedgerKind.CouponRedeemed, 0, gift.Id);
        }

        void Entry(LoyaltyLedgerKind kind, int delta, Guid? coupon = null) =>
            db.Add(new LoyaltyLedgerEntry(order.BusinessId, member.Id, order.ActorId, order.Id, coupon, null, kind, delta, null, now));
    }
}
