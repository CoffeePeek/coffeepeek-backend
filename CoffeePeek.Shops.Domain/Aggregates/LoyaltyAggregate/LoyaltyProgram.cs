using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;

public sealed class LoyaltyProgram
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid BusinessId { get; private set; }
    public string Name { get; private set; } = "";
    public DateTime CreatedAtUtc { get; private set; }
    public LoyaltyProgramStatus Status { get; private set; } = LoyaltyProgramStatus.Draft;
    public Guid? CurrentRuleVersionId { get; private set; }
    public long Revision { get; private set; } = 0;

    private LoyaltyProgram() { }

    public LoyaltyProgram(Guid businessId, string name, DateTime createdAtUtc)
    {
        BusinessId = LoyaltyValidation.Id(businessId);
        Name = LoyaltyValidation.Text(name, 200);
        CreatedAtUtc = LoyaltyValidation.Utc(createdAtUtc);
    }
}
