using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Shops.Domain.Aggregates.DiscoveryAggregate;

/// <summary>A coffee shop the person plans to visit. Independent of favorites and collections.</summary>
public sealed class WantToTryShop
{
    public Guid UserId { get; private set; }
    public Guid ShopId { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    private WantToTryShop() { }
    public WantToTryShop(Guid userId, Guid shopId, DateTime? createdAtUtc = null)
    {
        if (userId == Guid.Empty || shopId == Guid.Empty) throw new DomainException("Invalid want-to-try shop.");
        UserId = userId; ShopId = shopId; CreatedAtUtc = createdAtUtc ?? DateTime.UtcNow;
    }
}
