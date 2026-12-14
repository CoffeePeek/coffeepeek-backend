namespace CoffeePeek.Shops.Application.Features.Loyalty;

/// <summary>For quote construction only. Bind to the persisted order inside its uncommitted Shops transaction.</summary>
public interface ILoyaltyPresentationBinding
{
    Task BindAsync(ResolveLoyaltyPresentationQuery request, Guid orderId, string fingerprint, CancellationToken ct);
}
