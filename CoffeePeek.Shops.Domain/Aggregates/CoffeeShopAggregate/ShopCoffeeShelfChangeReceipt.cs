namespace CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;

// One permanent outcome per request. A rejected request must not be re-applied on a later
// broker replay even if a temporarily hidden shop or withdrawn product has returned.
public sealed record ShopCoffeeShelfChangeReceipt(
    Guid RequestId, Guid ShopId, Guid ReviewerId, string? RejectionReason, DateTime CompletedAtUtc);
