using Wolverine.Attributes;

namespace CoffeePeek.Shops.Application.Features.Discovery;

/// <summary>A check-in was created, so the shop leaves the person's want-to-try list.</summary>
[LocalQueue("want-to-try-visited")]
public sealed record WantToTryShopVisited(Guid UserId, Guid ShopId, DateTime CheckedInAtUtc);
