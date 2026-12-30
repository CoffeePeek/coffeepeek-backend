using System.ComponentModel.DataAnnotations;

namespace CoffeePeek.ShopsService.Controllers.Loyalty;

/// <summary>The café's public address and the <c>qr</c> value of the scanned link; omit the code to read the program without a scan.</summary>
public sealed record ScanLoyaltyQrRequest([Required, StringLength(100)] string ShopSlug, string? Code)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScanLoyaltyQrRequest);
}
