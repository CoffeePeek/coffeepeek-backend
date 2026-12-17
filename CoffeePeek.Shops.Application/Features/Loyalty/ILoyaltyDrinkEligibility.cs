namespace CoffeePeek.Shops.Application.Features.Loyalty;
/// <summary>Menus-owned definition validation, with locks during publication.</summary>
public interface ILoyaltyDrinkEligibility
{
    Task RequireActiveAsync(Guid[] drinkIds, CancellationToken ct);
}
