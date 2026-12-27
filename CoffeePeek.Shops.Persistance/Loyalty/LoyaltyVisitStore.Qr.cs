using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Domain.Aggregates.MenuAggregate;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Loyalty;

public sealed partial class LoyaltyVisitStore
{
    private const int MaxShownVisits = 5;
    private static readonly TimeSpan ShownVisitsWindow = TimeSpan.FromMinutes(5);

    public async Task<LoyaltyShopQrDto> PhoneQrAsync(GetLoyaltyPhoneQrQuery query, CancellationToken ct)
    {
        Actor(query.ActorId);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var point = await PointAsync(query.ShopId, ct);
        await work.RequirePointAsync(query.ActorId, point.BusinessId, point.Id, ct);
        var shop = await ShopAsync(point.ShopId, ct);
        await tx.CommitAsync(ct);
        var now = Now;
        var expires = now.Add(PhoneQrLifetime);
        return Qr(shop, codes.Issue(LoyaltyCodePurpose.PhoneQr, expires, shop.ShopId, query.ActorId), now, now.Add(PhoneQrRefresh), expires);
    }

    public async Task<LoyaltyShownVisitDto[]> ShownVisitsAsync(GetLoyaltyShownVisitsQuery query, CancellationToken ct)
    {
        Actor(query.ActorId);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var point = await PointAsync(query.ShopId, ct);
        await work.RequirePointAsync(query.ActorId, point.BusinessId, point.Id, ct);
        var since = Now - ShownVisitsWindow;
        var visits = await VisitsAt(point).Where(x => x.ShownByUserId == query.ActorId && x.CreatedAtUtc > since)
            .OrderByDescending(x => x.CreatedAtUtc).ThenByDescending(x => x.Id).Take(MaxShownVisits)
            .Join(db.Set<LoyaltyRuleVersion>(), x => new { x.BusinessId, Id = x.RuleVersionId }, r => new { r.BusinessId, r.Id }, (x, rule) => new
            {
                Visit = x, rule.BenefitKind, rule.DiscountPercent, rule.Threshold,
                Drink = db.Set<CoffeeDrinkDefinition>().Where(d => d.Id == x.DrinkId)
                    .Select(d => new LoyaltyVisitDrinkDto(d.Id, d.Slug, d.NameRu, d.NameEn)).FirstOrDefault(),
                Stamps = db.Set<LoyaltyLedgerEntry>().Where(e => e.BusinessId == x.BusinessId && e.MembershipId == x.MembershipId &&
                    e.CreatedAtUtc <= x.CreatedAtUtc).Sum(e => e.StampDelta)
            }).ToArrayAsync(ct);
        await tx.CommitAsync(ct);
        return [.. visits.OrderByDescending(x => x.Visit.CreatedAtUtc).Select(x => new LoyaltyShownVisitDto(x.Visit.Id, x.Visit.Result,
            x.Drink ?? new(x.Visit.DrinkId, "", "", ""), x.Stamps, x.BenefitKind == LoyaltyBenefitKind.PermanentDiscount ? 0 : x.Threshold,
            x.BenefitKind, x.DiscountPercent, x.Visit.CreatedAtUtc))];
    }

    /// <summary>Works without a program too: the link then simply opens an ordinary check-in.</summary>
    public async Task<LoyaltyShopQrDto> PrintedQrAsync(GetLoyaltyPrintedQrQuery query, CancellationToken ct)
    {
        Actor(query.ActorId);
        if ((await shops.ReadAsync(query.ActorId, [query.ShopId], false, ct)).Length != 1) throw Missing();
        var shop = await ShopAsync(query.ShopId, ct);
        return Qr(shop, codes.Issue(LoyaltyCodePurpose.PrintedQr, null, shop.ShopId), Now, null, null);
    }

    private LoyaltyShopQrDto Qr(LoyaltyShopPublicInfo shop, string code, DateTime now, DateTime? refresh, DateTime? expires) =>
        new(shop.ShopId, shop.Name, codes.Link(shop.Slug ?? shop.ShopId.ToString(), code), refresh, expires, now);
}
