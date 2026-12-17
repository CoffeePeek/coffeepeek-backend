namespace CoffeePeek.Shops.Application.Features.Loyalty;

public sealed record ResolveLoyaltyPresentationQuery(Guid ActorId, string Token, Guid PointId)
{
    public override string ToString() => nameof(ResolveLoyaltyPresentationQuery);
}
