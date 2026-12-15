namespace CoffeePeek.Shops.Domain.Aggregates.MenuAggregate;

public sealed record OwnerShopMenuOrder(IReadOnlyList<Guid> DrinkIds, IReadOnlySet<Guid> EligibleDrinkIds);
