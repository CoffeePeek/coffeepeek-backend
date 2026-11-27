namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>Attribution-owned account deletion port; called only by the confirmed deletion workflow.</summary>
public interface IAttributionPrivacyStore
{
    Task DeleteAccountAsync(Guid userId, CancellationToken ct);
}
