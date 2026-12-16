namespace CoffeePeek.Shops.Application.Features.Loyalty;

public sealed record LoyaltyCheckinCommand(Guid ActorId, Guid CheckInAttemptId, Guid CoffeeShopId,
    string? ScanToken, bool ReadOnly = false)
{
    public override string ToString() => nameof(LoyaltyCheckinCommand);
}
