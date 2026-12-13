namespace CoffeePeek.Shops.Application.Features.Loyalty;

public sealed record LoyaltyAccrualLine(Guid LineId, Guid DrinkDefinitionId, int Quantity, int PaidUnits,
    int FreeUnits, int StampUnits);
