namespace CoffeePeek.Shops.Application.Features.Loyalty;

/// <summary>Without a code this only describes the program, for example to suggest scanning the QR.</summary>
public sealed record ScanLoyaltyQrQuery(Guid ActorId, string ShopSlug, string? Code)
{
    public override string ToString() => nameof(ScanLoyaltyQrQuery);
}
