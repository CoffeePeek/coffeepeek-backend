namespace CoffeePeek.Account.Domain.Entities.UserAggregate;

public interface IAdminUserQueryRepository
{
    Task<(IReadOnlyList<AdminUserListItem> Items, int TotalCount)> GetUsersAsync(
        int page,
        int pageSize,
        string? search,
        string? role,
        UserActivityFilter? activity,
        CancellationToken ct = default,
        AdminUserActivityOrdering? ordering = null);

    Task<IReadOnlyDictionary<Guid, int>> GetRoasterActivityAsync(Guid[] publishedRoasterIds, CancellationToken ct);

    Task<AdminUserStats> GetStatsAsync(CancellationToken ct = default);

    /// <summary>New user registrations per UTC day for users created at or after <paramref name="fromUtcDate"/>.</summary>
    Task<IReadOnlyDictionary<DateOnly, int>> GetNewUsersPerDayAsync(DateTime fromUtcDate, CancellationToken ct = default);

    /// <summary>Distinct users with a login/refresh per UTC day at or after <paramref name="fromUtcDate"/>.</summary>
    Task<IReadOnlyDictionary<DateOnly, int>> GetDailyActiveUsersPerDayAsync(DateTime fromUtcDate, CancellationToken ct = default);
}
