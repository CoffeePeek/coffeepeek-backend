using CoffeePeek.Shops.Application.Features.Loyalty;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Loyalty;

public sealed partial class LoyaltyVisitStore
{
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
