using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;

public sealed class LoyaltyPoint
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid BusinessId { get; private set; }
    public Guid ShopId { get; private set; }
    public long OwnerBindingRevision { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public bool IsActive { get; private set; } = true;

    private LoyaltyPoint() { }

    public LoyaltyPoint(Guid businessId, Guid shopId, long ownerBindingRevision, DateTime createdAtUtc)
    {
        BusinessId = LoyaltyValidation.Id(businessId);
        ShopId = LoyaltyValidation.Id(shopId);
        if (ownerBindingRevision < 0) throw new DomainException("Ownership revision cannot be negative.");
        OwnerBindingRevision = ownerBindingRevision;
        CreatedAtUtc = LoyaltyValidation.Utc(createdAtUtc);
    }
}
