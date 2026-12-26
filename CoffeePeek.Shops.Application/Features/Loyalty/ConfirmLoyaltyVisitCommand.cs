namespace CoffeePeek.Shops.Application.Features.Loyalty;

public sealed record ConfirmLoyaltyVisitCommand(Guid ActorId, Guid RequestId, Guid ShopId, Guid DrinkId, string VisitToken)
{
    public override string ToString() => nameof(ConfirmLoyaltyVisitCommand);
}
