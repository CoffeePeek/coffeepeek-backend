namespace CoffeePeek.Shops.Application.Features.Loyalty;

public sealed record LoyaltyCheckinDto(Guid CheckInAttemptId, Guid CoffeeShopId, string? Token,
    DateTime ExpiresAt, string Status, DateTime ServerTime)
{
    public override string ToString() => nameof(LoyaltyCheckinDto);
}
