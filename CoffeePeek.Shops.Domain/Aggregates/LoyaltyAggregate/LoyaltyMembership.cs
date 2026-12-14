using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;

public sealed class LoyaltyMembership
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid BusinessId { get; private set; }
    public Guid ProgramId { get; private set; }
    public Guid UserId { get; private set; }
    public Guid RuleVersionId { get; private set; }
    public int Threshold { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public int Progress { get; private set; } = 0;
    public long Revision { get; private set; } = 0;

    private LoyaltyMembership() { }

    public LoyaltyMembership(Guid businessId, Guid programId, Guid userId, Guid ruleVersionId, int threshold, DateTime createdAtUtc)
    {
        BusinessId = LoyaltyValidation.Id(businessId);
        ProgramId = LoyaltyValidation.Id(programId);
        UserId = LoyaltyValidation.Id(userId);
        RuleVersionId = LoyaltyValidation.Id(ruleVersionId);
        Threshold = LoyaltyValidation.Positive(threshold);
        CreatedAtUtc = LoyaltyValidation.Utc(createdAtUtc);
    }
}
