namespace CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;

// Branch inventory is distinct from a roaster's imported offer, including imported in_store offers.
public sealed class ShopCoffeeShelfItem(Guid shopId, Guid coffeeProductId, int weightGrams, bool isAvailable)
{
    public Guid ShopId { get; private set; } = shopId;
    public Guid CoffeeProductId { get; private set; } = coffeeProductId;
    public int WeightGrams { get; private set; } = weightGrams;
    public bool IsAvailable { get; private set; } = isAvailable;

    public void SetAvailability(bool available) => IsAvailable = available;
}
