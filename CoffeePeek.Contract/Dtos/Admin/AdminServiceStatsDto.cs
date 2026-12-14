namespace CoffeePeek.Contract.Dtos.Admin;

public record AdminServiceStatsDto(
    int TotalCoffeeShops = 0,
    int TotalCheckIns = 0,
    int NewCoffeeShopsToday = 0,
    int NewCheckInsToday = 0,
    int PendingModerationShops = 0,
    int PendingModerationCheckIns = 0);
