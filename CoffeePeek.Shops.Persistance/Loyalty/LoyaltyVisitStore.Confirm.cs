using System.Text.Json;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Persistance.AccountDeletion;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Loyalty;

public sealed partial class LoyaltyVisitStore
{
    private const string Operation = "GuestVisit";

    public async Task<LoyaltyVisitDto> ConfirmAsync(ConfirmLoyaltyVisitCommand command, CancellationToken ct)
    {
        Actor(command.ActorId);
        if (command.RequestId == Guid.Empty || command.ShopId == Guid.Empty || command.DrinkId == Guid.Empty || command.VisitToken is null)
            throw new ValidationException("Request, café, drink and visit token are required.", "INVALID_REQUEST");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var point = await PointAsync(command.ShopId, ct);
        var presenter = await PresenterAsync(command, point, ct);
        await LoyaltyPersonLock.AcquireAsync(db, presenter is { } shownBy ? [command.ActorId, shownBy] : [command.ActorId], ct);
        await DeletedAccountGuard.EnsureNotDeletedAsync(db, command.ActorId, ct);
        // The guest's own lock above serializes their parallel requests, including the ones that create the card.
        // The business row is only shared: rules cannot change underneath, while guests of other points do not wait.
        var business = await programs.BusinessAsync(point.BusinessId, ct, LoyaltyBusinessLock.Shared);
        var hash = LoyaltyProgramStore.Hash(new { command.ShopId, command.DrinkId });
        var replay = await programs.ReceiptAsync<LoyaltyVisitDto>(command.ActorId, business.Id, command.RequestId, Operation, hash, ct);
        if (replay is not null) return replay;

        var cafe = await CafeAsync(business, point, true, ct);
        var card = await CardAsync(cafe, command.ActorId, ct);
        var source = await RequireAllowedAsync(command, cafe, card, ct);
        var drink = card.DrinkIds.Contains(command.DrinkId) ? (await DrinksAsync([command.DrinkId], ct)).SingleOrDefault() : null;
        if (drink is null) throw new ValidationException("This drink does not take part right now.", "DRINK_NOT_ELIGIBLE");

        var result = Apply(command, cafe, card, source, drink);
        db.Add(new LoyaltyOperationReceipt(business.Id, command.ActorId, command.RequestId, Operation, hash,
            JsonSerializer.Serialize(result, JsonSerializerOptions.Web), result.CreatedAtUtc));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return result;
    }

    /// <summary>The visit names whoever showed the QR, so that person is locked too. Their access is checked after the locks.</summary>
    private async Task<Guid?> PresenterAsync(ConfirmLoyaltyVisitCommand command, LoyaltyPoint point, CancellationToken ct)
    {
        var business = await db.Set<LoyaltyBusiness>().AsNoTracking().SingleAsync(x => x.Id == point.BusinessId, ct);
        foreach (var user in await PresentersAsync(business, point.Id, ct))
            if (codes.Matches(command.VisitToken, LoyaltyCodePurpose.PhoneVisit, out _, [command.ActorId, command.ShopId, user])) return user;
        return null;
    }

    private async Task<Source> RequireAllowedAsync(ConfirmLoyaltyVisitCommand command, Cafe cafe, Card card, CancellationToken ct)
    {
        if (cafe.Program.Status != LoyaltyProgramStatus.Active)
            throw new ConflictException("The program is paused.", "PROGRAM_PAUSED");
        if (await LimitAsync(cafe, card, ct) is not null)
            throw new ConflictException("This café already counted a drink recently.", "STAMP_LIMIT");
        var source = await SourceAsync(command.VisitToken, cafe, LoyaltyCodePurpose.PrintedVisit, LoyaltyCodePurpose.PhoneVisit,
            [command.ActorId, command.ShopId], ct) ?? throw new ValidationException("Scan the café QR.", "INVALID_QR");
        if (source.Expired) throw new ConflictException("Scan the café QR again.", "QR_EXPIRED");
        if (!Accepts(cafe, source))
            throw new ConflictException("This café counts drinks only by the barista's QR.", "PRINTED_QR_OFF");
        return source;
    }

    private LoyaltyVisitDto Apply(ConfirmLoyaltyVisitCommand command, Cafe cafe, Card card, Source source, LoyaltyVisitDrinkDto drink)
    {
        var now = Now;
        var member = card.Member;
        if (member is null)
        {
            member = new(cafe.Business.Id, cafe.Program.Id, command.ActorId, card.Rule.Id, card.Rule.Threshold, now);
            db.Add(member);
        }
        if (card.Expired)
        {
            Entry(LoyaltyLedgerKind.StampDebit, -member.Progress, null, "Stamps expired.");
            member.ClearStamps();
        }
        if (member.Progress == 0) member.StartRound(card.Rule);
        var visit = new LoyaltyVisit(member, cafe.PointId, command.DrinkId, source.Qr, source.ShownBy, card.Next, now);
        db.Add(visit);
        if (card.Next == LoyaltyVisitResult.Stamp)
        {
            member.AddStamp();
            Entry(LoyaltyLedgerKind.StampCredit, 1, visit.Id);
        }
        else if (!card.Permanent)
        {
            Entry(LoyaltyLedgerKind.StampDebit, -member.Progress, visit.Id);
            member.TakeBenefit();
        }

        DateTime? next = card.Permanent ? null : now.AddHours(cafe.Current.StampIntervalHours);
        return new(visit.Id, command.ShopId, cafe.Shop.Name, card.Next, drink, member.Progress, card.StampsNeeded,
            !card.Permanent && member.Progress == member.Threshold, card.Rule.BenefitKind, card.Rule.DiscountPercent, now, next);

        // The ledger cannot be changed later, so it names the guest's card and not their account.
        void Entry(LoyaltyLedgerKind kind, int delta, Guid? visitId, string? reason = null) => db.Add(new LoyaltyLedgerEntry(
            member.BusinessId, member.Id, member.Id, null, null, null, kind, delta, reason, now, visitId));
    }
}
