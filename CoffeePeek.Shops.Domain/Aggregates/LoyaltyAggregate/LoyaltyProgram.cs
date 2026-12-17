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

    public void TouchDraft(long expectedRevision)
    {
        RequireEditable(expectedRevision);
        Revision = checked(Revision + 1);
    }
    public void Publish(LoyaltyRuleVersion rule, string name, long expectedRevision)
    {
        RequireEditable(expectedRevision);
        if (rule.BusinessId != BusinessId || rule.ProgramId != Id)
            throw new DomainException("Rule belongs to another program.");
        Name = LoyaltyValidation.Text(name, 200);
        CurrentRuleVersionId = rule.Id;
        if (Status == LoyaltyProgramStatus.Draft) Status = LoyaltyProgramStatus.Active;
        Revision = checked(Revision + 1);
    }
    public void SetPaused(bool paused, long expectedRevision)
    {
        RequireEditable(expectedRevision);
        var expected = paused ? LoyaltyProgramStatus.Active : LoyaltyProgramStatus.Paused;
        if (Status != expected) throw new ConflictException("Program state changed.", "RULES_CHANGED");
        Status = paused ? LoyaltyProgramStatus.Paused : LoyaltyProgramStatus.Active;
        Revision = checked(Revision + 1);
    }
    private void RequireEditable(long expectedRevision)
    {
        if (expectedRevision != Revision || Status is LoyaltyProgramStatus.Closing or LoyaltyProgramStatus.Closed)
            throw new ConflictException("Program revision or state changed.", "RULES_CHANGED");
    }
}
