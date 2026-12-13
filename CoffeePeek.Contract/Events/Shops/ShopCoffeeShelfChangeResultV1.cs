namespace CoffeePeek.Contract.Events.Shops;

public sealed record ShopCoffeeShelfChangeResultV1(
    Guid RequestId, Guid ShopId, Guid ReviewerId, string? RejectionReason, DateTime CompletedAtUtc);
