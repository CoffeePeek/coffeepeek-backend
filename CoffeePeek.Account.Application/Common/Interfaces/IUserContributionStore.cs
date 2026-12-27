using CoffeePeek.Account.Domain.Entities.UserAggregate;

namespace CoffeePeek.Account.Application.Common.Interfaces;

public interface IUserContributionStore
{
    /// <summary>Counts the entity once. Returns false when the author does not exist.</summary>
    Task<bool> CreditAsync(UserContributionKind kind, Guid userId, Guid entityId, CancellationToken ct);
}
