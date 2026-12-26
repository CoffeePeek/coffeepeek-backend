namespace CoffeePeek.Shops.Application.Features.Loyalty;

/// <summary>A printed QR is permanent, so its refresh and expiry times are empty.</summary>
public sealed record LoyaltyShopQrDto(Guid ShopId, string ShopName, string Url, DateTime? RefreshAtUtc,
    DateTime? ExpiresAtUtc, DateTime ServerTime)
{
    public override string ToString() => nameof(LoyaltyShopQrDto);
}
