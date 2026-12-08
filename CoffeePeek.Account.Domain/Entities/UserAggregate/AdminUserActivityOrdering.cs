namespace CoffeePeek.Account.Domain.Entities.UserAggregate;

public sealed record AdminUserActivityOrdering(string SortBy, string SortDirection,
    IReadOnlyDictionary<Guid, AdminUserActivityCounts> Counts);
