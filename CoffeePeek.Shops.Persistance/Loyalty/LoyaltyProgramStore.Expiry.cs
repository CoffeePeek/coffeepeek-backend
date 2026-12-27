using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Loyalty;

public sealed partial class LoyaltyProgramStore
{
    /// <summary>
    /// Cards whose stamps have expired but are still stored: the ledger records it only with the guest's next drink.
    /// The term comes from the rules of the started round and runs from the last stamp that was not cancelled.
    /// </summary>
    internal Task<HashSet<Guid>> ExpiredCards(Guid business, Guid[] cards, DateTime now, CancellationToken ct) => ExpiredCards([business], cards, now, ct);
    private async Task<HashSet<Guid>> ExpiredCards(Guid[] businesses, Guid[] cards, DateTime now, CancellationToken ct)
    {
        var ledger = db.Set<LoyaltyLedgerEntry>();
        var rows = await db.Set<LoyaltyMembership>().Where(x => businesses.Contains(x.BusinessId) && cards.Contains(x.Id) && x.Progress > 0)
            .Join(db.Set<LoyaltyRuleVersion>().Where(x => x.StampValidityDays != null),
                x => new { x.BusinessId, Id = x.RuleVersionId }, x => new { x.BusinessId, x.Id },
                (card, rule) => new
                {
                    card.Id,
                    Days = rule.StampValidityDays!.Value,
                    Last = ledger.Where(x => x.BusinessId == card.BusinessId && x.MembershipId == card.Id && x.StampDelta > 0 &&
                        !ledger.Any(c => c.BusinessId == card.BusinessId && c.OriginEntryId == x.Id && c.Kind == LoyaltyLedgerKind.Correction))
                        .Max(x => (DateTime?)x.CreatedAtUtc)
                }).ToArrayAsync(ct);
        return [.. rows.Where(x => x.Last?.AddDays(x.Days) <= now).Select(x => x.Id)];
    }
}
