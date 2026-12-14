namespace CoffeePeek.Shops.Application.Features.Loyalty;
/// <summary>Requires an existing Shops transaction. Locks remain held until that transaction completes.</summary>
public interface ILoyaltyWorkAuthorization
{
    Task<LoyaltyWorkPoint> RequirePointAsync(Guid actor, Guid businessId, Guid pointId, CancellationToken ct);
}
