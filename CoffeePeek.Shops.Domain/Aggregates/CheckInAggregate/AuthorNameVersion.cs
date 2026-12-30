namespace CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate;

/// <summary>When the author's name on check-ins last changed, so a late event cannot bring an earlier name back.</summary>
public sealed class AuthorNameVersion
{
    public Guid UserId { get; private set; }
    public DateTime ChangedAtUtc { get; private set; }

    private AuthorNameVersion() { }
}
