using CoffeePeek.Contract.Dtos.CoffeeShop;

namespace CoffeePeek.Contract.Dtos.CheckIns;

public sealed record CurrentCheckInsPage(
    ModerationReviewDto[] Items, int TotalItems, int TotalPages, int CurrentPage, int PageSize);
