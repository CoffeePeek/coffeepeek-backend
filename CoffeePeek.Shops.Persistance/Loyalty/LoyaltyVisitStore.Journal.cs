using System.Data;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Domain.Aggregates.MenuAggregate;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Loyalty;

public sealed partial class LoyaltyVisitStore
{
    private const int MaxSummaryDays = 366;
    private const int MaxFlaggedGuests = 50;
    private const int OftenAtLimitVisits = 3;
    private const int PrintedOnlyVisits = 5;

    public async Task<LoyaltyPage<LoyaltyJournalItem>> JournalAsync(GetLoyaltyJournalQuery query, CancellationToken ct)
    {
        if (query.Limit is < 1 or > 100) throw new ValidationException("Limit must be from 1 to 100.", "INVALID_REQUEST");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var point = await OwnedPointAsync(query.ActorId, query.ShopId, LoyaltyBusinessLock.None, ct);
        var scope = $"visits:{point.Id}:{query.GuestId}";
        var cursor = pages.Decode(query.Cursor, query.ActorId, scope);
        var rows = VisitsAt(point);
        if (query.GuestId is { } guest) rows = rows.Where(x => x.MembershipId == guest);
        if (cursor is not null) rows = rows.Where(x => EF.Functions.LessThan(ValueTuple.Create(x.CreatedAtUtc, x.Id), ValueTuple.Create(cursor.CreatedAtUtc, cursor.Id)));
        var found = await rows.OrderByDescending(x => x.CreatedAtUtc).ThenByDescending(x => x.Id).Take(query.Limit + 1).ToArrayAsync(ct);
        var selected = found.Take(query.Limit).ToArray();
        var items = await JournalItemsAsync(selected, ct);
        await tx.CommitAsync(ct);
        var next = found.Length > query.Limit ? pages.Encode(new(query.ActorId, scope, selected[^1].CreatedAtUtc, 0, selected[^1].Id)) : null;
        return new(items, next, Now);
    }

    public async Task<LoyaltyJournalSummary> SummaryAsync(GetLoyaltyJournalSummaryQuery query, CancellationToken ct)
    {
        DateTime from = query.From.UtcDateTime, to = query.To.UtcDateTime;
        if (from >= to || to - from > TimeSpan.FromDays(MaxSummaryDays))
            throw new ValidationException("Choose a period of up to one year.", "INVALID_REQUEST");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var point = await OwnedPointAsync(query.ActorId, query.ShopId, LoyaltyBusinessLock.None, ct);
        var visits = VisitsAt(point).Where(x => x.CreatedAtUtc >= from && x.CreatedAtUtc < to);
        var counted = visits.Where(x => !Cancellations.Any(c => c.BusinessId == x.BusinessId && c.VisitId == x.Id));
        var stamps = await counted.CountAsync(x => x.Result == LoyaltyVisitResult.Stamp, ct);
        var benefits = await counted.CountAsync(x => x.Result == LoyaltyVisitResult.Benefit, ct);
        var guests = await counted.Select(x => x.MembershipId).Distinct().CountAsync(ct);
        var cancelled = await visits.CountAsync(ct) - stamps - benefits;
        var flagged = await FlaggedAsync(visits, ct);
        await tx.CommitAsync(ct);
        return new(from, to, stamps, benefits, guests, cancelled, flagged);
    }

    /// <summary>Repeating a cancellation changes nothing and returns the first one, so it needs no request id.</summary>
    public async Task<LoyaltyJournalItem> CancelStampAsync(CancelLoyaltyStampCommand command, CancellationToken ct)
    {
        var reason = command.Reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > 500)
            throw new ValidationException("Give a reason of up to 500 characters.", "INVALID_REQUEST");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Locks the business row, like every change of a card.
        var point = await OwnedPointAsync(command.ActorId, command.ShopId, LoyaltyBusinessLock.Exclusive, ct);
        var visit = await VisitsAt(point).SingleOrDefaultAsync(x => x.Id == command.VisitId, ct) ?? throw Missing();
        var item = (await JournalItemsAsync([visit], ct)).Single();
        if (item.Cancellation is null)
        {
            if (visit.Result != LoyaltyVisitResult.Stamp) throw new ConflictException("Only a stamp can be cancelled.", "NOT_A_STAMP");
            if (!item.CanCancel) throw new ConflictException("This stamp was already used or has expired.", "STAMP_SPENT");
            var credit = await db.Set<LoyaltyLedgerEntry>().AsNoTracking().SingleAsync(x => x.BusinessId == visit.BusinessId &&
                x.VisitId == visit.Id && x.Kind == LoyaltyLedgerKind.StampCredit, ct);
            var card = await db.Set<LoyaltyMembership>().SingleAsync(x => x.BusinessId == visit.BusinessId && x.Id == visit.MembershipId, ct);
            var now = Now;
            card.RemoveStamp();
            // Signed with the card, like the stamp itself: the ledger cannot forget an account later. Only the owner cancels.
            db.Add(new LoyaltyLedgerEntry(visit.BusinessId, card.Id, card.Id, null, null, credit.Id, LoyaltyLedgerKind.Correction,
                -credit.StampDelta, reason, now, visit.Id));
            await db.SaveChangesAsync(ct);
            item = item with { Cancellation = new(now, reason), CanCancel = false };
        }
        await tx.CommitAsync(ct);
        return item;
    }

    private IQueryable<LoyaltyLedgerEntry> Cancellations =>
        db.Set<LoyaltyLedgerEntry>().AsNoTracking().Where(x => x.VisitId != null && x.Kind == LoyaltyLedgerKind.Correction);

    private IQueryable<LoyaltyVisit> VisitsAt(LoyaltyPoint point) =>
        db.Set<LoyaltyVisit>().AsNoTracking().Where(x => x.BusinessId == point.BusinessId && x.PointId == point.Id);

    /// <summary>Reports read a snapshot without locks, so a long period does not hold up the stamps of the network.</summary>
    private async Task<LoyaltyPoint> OwnedPointAsync(Guid actor, Guid shop, LoyaltyBusinessLock held, CancellationToken ct)
    {
        Actor(actor);
        var point = await PointAsync(shop, ct);
        await programs.OwnerAsync(actor, point.BusinessId, ct, held);
        return point;
    }

    private async Task<LoyaltyJournalItem[]> JournalItemsAsync(LoyaltyVisit[] visits, CancellationToken ct)
    {
        if (visits.Length == 0) return [];
        var business = visits[0].BusinessId;
        Guid[] ids = [.. visits.Select(x => x.Id)], cards = [.. visits.Select(x => x.MembershipId).Distinct()],
            drinkIds = [.. visits.Select(x => x.DrinkId).Distinct()];
        var cancelled = await Cancellations.Where(x => x.BusinessId == business && ids.Contains(x.VisitId!.Value))
            .ToDictionaryAsync(x => x.VisitId!.Value, x => new LoyaltyStampCancellation(x.CreatedAtUtc, x.Reason!), ct);
        // Whatever took stamps off the card ended the round, so earlier stamps are no longer on it.
        var roundEnds = await db.Set<LoyaltyLedgerEntry>().Where(x => x.BusinessId == business && cards.Contains(x.MembershipId) &&
                x.Kind == LoyaltyLedgerKind.StampDebit).GroupBy(x => x.MembershipId)
            .Select(x => new { x.Key, At = x.Max(e => e.CreatedAtUtc) }).ToDictionaryAsync(x => x.Key, x => x.At, ct);
        var expired = await programs.ExpiredCards(business, cards, Now, ct);
        // Drinks that left the catalogue stay readable in the journal.
        var names = await db.Set<CoffeeDrinkDefinition>().AsNoTracking().Where(x => drinkIds.Contains(x.Id))
            .Select(x => new LoyaltyVisitDrinkDto(x.Id, x.Slug, x.NameRu, x.NameEn)).ToDictionaryAsync(x => x.DrinkId, ct);
        return [.. visits.Select(x =>
        {
            var cancellation = cancelled.GetValueOrDefault(x.Id);
            var onCard = !expired.Contains(x.MembershipId) &&
                (!roundEnds.TryGetValue(x.MembershipId, out var end) || x.CreatedAtUtc >= end);
            return new LoyaltyJournalItem(x.Id, x.CreatedAtUtc, x.MembershipId, names.GetValueOrDefault(x.DrinkId) ?? new(x.DrinkId, "", "", ""),
                x.Qr, x.Result, x.RepeatAttemptAtUtc, cancellation, x.Result == LoyaltyVisitResult.Stamp && cancellation is null && onCard);
        })];
    }

    /// <summary>"Only the printed QR" says something only where the barista also shows the phone QR.</summary>
    private async Task<LoyaltyFlaggedGuest[]> FlaggedAsync(IQueryable<LoyaltyVisit> visits, CancellationToken ct)
    {
        var phoneUsed = await visits.AnyAsync(x => x.Qr == LoyaltyQrKind.Phone, ct);
        var guests = await visits.GroupBy(x => x.MembershipId).Select(x => new
            {
                x.Key, Total = x.Count(), Repeats = x.Count(v => v.RepeatAttemptAtUtc != null), Printed = x.Count(v => v.Qr == LoyaltyQrKind.Printed)
            })
            .Where(x => x.Repeats >= OftenAtLimitVisits || phoneUsed && x.Total >= PrintedOnlyVisits && x.Printed == x.Total)
            .OrderByDescending(x => x.Repeats).ThenByDescending(x => x.Total).ThenBy(x => x.Key).Take(MaxFlaggedGuests).ToArrayAsync(ct);
        return [.. guests.Select(x => new LoyaltyFlaggedGuest(x.Key, x.Total, x.Repeats, x.Repeats >= OftenAtLimitVisits,
            phoneUsed && x.Total >= PrintedOnlyVisits && x.Printed == x.Total))];
    }
}
