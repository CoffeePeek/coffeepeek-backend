namespace CoffeePeek.Account.Application.Common.Interfaces;

public interface ICityResidentsQuery
{
    /// <summary>How many of these people are active accounts with the same profile city, ignoring letter case.</summary>
    Task<int> CountAsync(string city, IReadOnlyCollection<Guid> userIds, CancellationToken ct);
}
