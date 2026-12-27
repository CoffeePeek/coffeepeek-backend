namespace CoffeePeek.Shops.Application.Features.Loyalty;

public interface ILoyaltyPrivacyStore
{
    /// <summary>Runs in the caller's transaction. The café keeps its counts, but nothing leads back to the person.</summary>
    Task ForgetPersonAsync(Guid userId, CancellationToken ct);
}
