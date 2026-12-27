namespace CoffeePeek.Account.Domain.Entities.UserAggregate;

/// <summary>One counted check-in or approved shop, independent of message delivery IDs.</summary>
public sealed class UserContributionCredit
{
    public UserContributionKind Kind { get; private set; }
    public Guid EntityId { get; private set; }
    public Guid UserId { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    private UserContributionCredit() { }
}
