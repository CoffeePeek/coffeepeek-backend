using System.Data;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Loyalty;

public sealed partial class LoyaltyVisitStore
{
    public async Task<LoyaltyVisitPreviewDto> ScanAsync(ScanLoyaltyQrQuery query, CancellationToken ct)
    {
        Actor(query.ActorId);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        // The app knows a café only by its public address.
        var shopId = await directory.ResolveSlugAsync(query.ShopSlug, ct) ?? throw Missing();
        var point = await PointAsync(shopId, ct);
        var business = await db.Set<LoyaltyBusiness>().AsNoTracking().SingleAsync(x => x.Id == point.BusinessId, ct);
        var cafe = await CafeAsync(business, point, false, ct);
        var source = query.Code is null ? null : await SourceAsync(query.Code, cafe, LoyaltyCodePurpose.PrintedQr,
            LoyaltyCodePurpose.PhoneQr, [shopId], ct) ?? throw new ValidationException("This is not a QR of this café.", "INVALID_QR");
        var card = await CardAsync(cafe, query.ActorId, ct);
        var limit = await LimitAsync(cafe, card, ct);
        var drinks = await DrinksAsync(card.DrinkIds, ct);
        var suggested = await SuggestedDrinkAsync(card, drinks, ct);
        await tx.CommitAsync(ct);

        var status = Status(cafe, source, limit?.EndsAtUtc);
        var now = Now;
        // The only thing a scan stores: a guest with a working QR who came back before the limit ended.
        if (status == LoyaltyVisitStatus.LimitActive && source is { Expired: false } && Accepts(cafe, source))
            await db.Set<LoyaltyVisit>().Where(x => x.BusinessId == business.Id && x.Id == limit!.VisitId && x.RepeatAttemptAtUtc == null)
                .ExecuteUpdateAsync(x => x.SetProperty(v => v.RepeatAttemptAtUtc, now), ct);
        DateTime? expires = status == LoyaltyVisitStatus.Ready ? now.Add(VisitLifetime) : null;
        return new(point.ShopId, cafe.Shop.Name, cafe.Program.Name, status, card.Stamps, card.StampsNeeded, card.Next,
            card.Rule.BenefitKind, card.Rule.DiscountPercent, drinks, suggested,
            expires is null ? null : VisitToken(query.ActorId, shopId, source!, expires.Value), expires, limit?.EndsAtUtc, now);
    }

    private static LoyaltyVisitStatus Status(Cafe cafe, Source? source, DateTime? limit) =>
        cafe.Program.Status != LoyaltyProgramStatus.Active ? LoyaltyVisitStatus.Paused
        : limit is not null ? LoyaltyVisitStatus.LimitActive
        : source is null ? LoyaltyVisitStatus.ScanRequired
        : source.Expired ? LoyaltyVisitStatus.CodeExpired
        : !Accepts(cafe, source) ? LoyaltyVisitStatus.PrintedQrOff
        : LoyaltyVisitStatus.Ready;

    private static bool Accepts(Cafe cafe, Source source) => source.Qr != LoyaltyQrKind.Printed || cafe.Current.PrintedQrStamps;

    // Bound to the guest and the café: a forwarded token is useless to anyone else.
    private string VisitToken(Guid actor, Guid shop, Source source, DateTime expires) => source.ShownBy is { } user
        ? codes.Issue(LoyaltyCodePurpose.PhoneVisit, expires, actor, shop, user)
        : codes.Issue(LoyaltyCodePurpose.PrintedVisit, expires, actor, shop);

    private async Task<Guid?> SuggestedDrinkAsync(Card card, LoyaltyVisitDrinkDto[] drinks, CancellationToken ct)
    {
        if (drinks.Length == 1) return drinks[0].DrinkId;
        if (card.Member is not { } member) return null;
        var ids = drinks.Select(x => x.DrinkId).ToArray();
        return await db.Set<LoyaltyVisit>().Where(x => x.BusinessId == member.BusinessId && x.MembershipId == member.Id &&
            ids.Contains(x.DrinkId)).OrderByDescending(x => x.CreatedAtUtc).Select(x => (Guid?)x.DrinkId).FirstOrDefaultAsync(ct);
    }
}
