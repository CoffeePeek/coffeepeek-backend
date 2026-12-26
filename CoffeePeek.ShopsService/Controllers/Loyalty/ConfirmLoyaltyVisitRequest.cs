namespace CoffeePeek.ShopsService.Controllers.Loyalty;

/// <summary>Repeat the same request id after a lost answer; it never adds a second stamp.</summary>
public sealed record ConfirmLoyaltyVisitRequest(Guid RequestId, Guid ShopId, Guid DrinkId, string VisitToken)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ConfirmLoyaltyVisitRequest);
}
