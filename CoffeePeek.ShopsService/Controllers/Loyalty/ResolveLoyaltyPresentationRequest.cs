namespace CoffeePeek.ShopsService.Controllers.Loyalty;

/// <summary>The opaque code is accepted only in the authenticated POST body.</summary>
public sealed record ResolveLoyaltyPresentationRequest(string Token, Guid PointId)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ResolveLoyaltyPresentationRequest);
}
