using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;

public sealed class LoyaltyBusiness
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid OwnerUserId { get; private set; }
    public string Name { get; private set; } = "";
    public DateTime CreatedAtUtc { get; private set; }

    private LoyaltyBusiness() { }

    public LoyaltyBusiness(Guid ownerUserId, string name, DateTime createdAtUtc)
    {
        OwnerUserId = LoyaltyValidation.Id(ownerUserId);
        Name = LoyaltyValidation.Text(name, 200);
        CreatedAtUtc = LoyaltyValidation.Utc(createdAtUtc);
    }
}
