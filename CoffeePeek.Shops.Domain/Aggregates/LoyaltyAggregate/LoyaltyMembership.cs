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

    /// <summary>An empty card takes the current rules. A started round keeps the rules it began with.</summary>
    public void StartRound(LoyaltyRuleVersion rule)
    {
        if (Progress != 0 || rule.BusinessId != BusinessId || rule.ProgramId != ProgramId)
            throw new DomainException("A new round needs an empty card of the same program.");
        RuleVersionId = rule.Id;
        Threshold = rule.Threshold;
    }

    /// <summary>A full card keeps its stamps until the guest takes the benefit.</summary>
    public void AddStamp()
    {
        if (Progress >= Threshold) throw new DomainException("The card is already full.");
        Progress++;
        Revision++;
    }

    /// <summary>The owner cancelled a stamp of the current round.</summary>
    public void RemoveStamp()
    {
        if (Progress == 0) throw new DomainException("The card has no stamps.");
        Progress--;
        Revision++;
    }

    public void TakeBenefit()
    {
        if (Progress != Threshold) throw new DomainException("The card is not full yet.");
        ClearStamps();
    }

    public void ClearStamps()
    {
        Progress = 0;
        Revision++;
    }
}
