namespace CoffeePeek.ShopsService.Controllers.Loyalty;

/// <summary>The code is the <c>qr</c> value of the scanned link; omit it to read the program without a scan.</summary>
public sealed record ScanLoyaltyQrRequest(Guid ShopId, string? Code)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScanLoyaltyQrRequest);
}
