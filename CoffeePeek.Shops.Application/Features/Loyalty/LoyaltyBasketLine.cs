namespace CoffeePeek.Shops.Application.Features.Loyalty;

public sealed record LoyaltyBasketLine(Guid LineId, Guid DrinkDefinitionId, int Quantity);
