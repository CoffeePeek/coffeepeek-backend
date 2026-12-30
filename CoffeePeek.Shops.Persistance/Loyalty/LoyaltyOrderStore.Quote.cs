using System.Text.Json;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Loyalty;

public sealed partial class LoyaltyOrderStore
{
    public async Task<LoyaltyQuote> QuoteAsync(LoyaltyQuoteInput input, CancellationToken ct)
    {
        if (input.RequestId == Guid.Empty || input.ClientOrderId == Guid.Empty || input.PresentationToken is not { Length: 64 } ||
            input.Lines == null || input.Lines.Length > limits.MaxLines) throw Invalid();
        // Copy caller-owned arrays before the first await. Order is significant when a cycle changes rules.
        var lines = input.Lines.ToArray();
        LoyaltyAccrualCalculator.Validate(lines, input.EarnedRewardLineId, limits, input.ExistingCoupon);
        var hash = LoyaltyProgramStore.Hash(new { input.ClientOrderId, input.PointId, input.PresentationToken, lines, input.EarnedRewardLineId });
        // Keep pre-existing accrual fingerprints stable. Bind both coupon identity and selected line for redemption.
        if (input.ExistingCoupon != null) hash = LoyaltyProgramStore.Hash(new { basket = hash, input.ExistingCoupon });
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LoyaltyPersonLock.LockAsync(db, ct, input.ActorId);
        var access = await presentations.RequireWorkAsync(input.ActorId, input.PointId, ct);
        var business = access.BusinessId;
        var replay = await programs.ReceiptAsync<LoyaltyQuote>(input.ActorId, business, input.RequestId, "Quote", hash, ct);
        var prior = await db.Set<LoyaltyOrder>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.BusinessId == business && x.ClientOrderId == input.ClientOrderId, ct);
        if (replay != null && prior?.Id != replay.OrderId) throw Conflict();
        if (prior != null)
        {
            if (prior.ActorId != input.ActorId || prior.Fingerprint != hash) throw Conflict();
            var existing = await ReadSnapshot(prior, access, ct);
            var held = await LockCard(business, prior.MembershipId, ct);
            var payable = await IsPayable(prior, held, existing, ct);
            var replayTime = Now;
            if (prior.State != LoyaltyOrderState.Reserved || prior.ExpiresAtUtc <= replayTime)
                throw new ConflictException("Read the order outcome.", "QUOTE_EXPIRED");
            if (!payable)
                throw new ConflictException("Order no longer payable.", "RULES_CHANGED");
            var result = existing.Quote with { ServerTime = replayTime };
            if (replay == null) await SaveReceipt(prior, input.RequestId, "Quote", hash, result, ct);
            await tx.CommitAsync(ct);
            return result;
        }

        var scan = new ResolveLoyaltyPresentationQuery(input.ActorId, input.PresentationToken, input.PointId);
        var scoped = await presentations.InspectForQuoteAsync(scan, ct);
        var member = await LockCard(business, scoped.MembershipId, ct);
        await drinks.RequireActiveAsync(lines.Select(x => x.DrinkDefinitionId).Distinct().ToArray(), ct);
        var plan = LoyaltyAccrualCalculator.Calculate(scoped, lines, input.EarnedRewardLineId, limits, input.ExistingCoupon);
        var hold = input.ExistingCoupon is { } selected ? await LockCoupon(member, selected.CouponId, input.PointId, ct) : null;
        var paused = hold != null && !await IsActive(member, ct);
        var now = Now;
        var deadline = now.AddMinutes(5);
        // The reservation must never extend the original benefit's lifetime.
        if (hold != null && hold.ExpiresAt < deadline) deadline = hold.ExpiresAt;
        if (deadline <= now) throw Unavailable();
        await db.Set<LoyaltyOrder>().Where(x => x.BusinessId == business && x.MembershipId == member.Id &&
            x.State == LoyaltyOrderState.Reserved && x.ExpiresAtUtc <= now).ExecuteUpdateAsync(set => set
                .SetProperty(x => x.State, LoyaltyOrderState.Expired).SetProperty(x => x.Revision, x => x.Revision + 1), ct);
        var order = new LoyaltyOrder(business, input.ClientOrderId, member.Id, input.PointId, input.ActorId,
            hash, deadline, now, hold?.CouponId);
        var quote = new LoyaltyQuote(order.Id, Guid.NewGuid(), order.QuoteRevision, input.PointId, now, order.ExpiresAtUtc,
            now, scoped.NextRule is { } next ? [scoped.Rule, next] : [scoped.Rule], plan, input.ExistingCoupon);
        var snapshot = new Snapshot(quote, access.GrantId, access.AccessRevision, member.Revision, hold, paused);
        db.Add(order);
        db.Add(new LoyaltyOrderSnapshot(business, order.Id, JsonSerializer.Serialize(snapshot, JsonSerializerOptions.Web)));
        await SaveReceipt(order, input.RequestId, "Quote", hash, quote, ct);
        await presentations.BindAsync(scan, order.Id, hash, ct);
        await tx.CommitAsync(ct);
        return quote;
    }
}
