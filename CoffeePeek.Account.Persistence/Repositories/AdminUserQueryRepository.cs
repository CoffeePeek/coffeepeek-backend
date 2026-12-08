using System.Data;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Persistence.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Account.Persistence.Repositories;

public class AdminUserQueryRepository(AccountDbContext dbContext) : IAdminUserQueryRepository
{
    public async Task<(IReadOnlyList<AdminUserListItem> Items, int TotalCount)> GetUsersAsync(
        int page,
        int pageSize,
        string? search,
        string? role,
        UserActivityFilter? activity,
        CancellationToken ct = default,
        AdminUserActivityOrdering? ordering = null)
    {
        var query = BuildUsersQuery(search, role, activity, DateTime.UtcNow);

        var totalCount = await query.CountAsync(ct);

        var items = await ApplyOrdering(query, ordering)
            .Skip((int)Math.Min((long)(page - 1) * pageSize, int.MaxValue))
            .Take(pageSize)
            .Select(user => new AdminUserListItem(
                user, user.RefreshTokens.Max(token => (DateTime?)token.CreatedAtUtc)))
            .ToListAsync(ct);

        return (items, totalCount);
    }

    internal static IOrderedQueryable<User> ApplyOrdering(IQueryable<User> query, AdminUserActivityOrdering? ordering)
    {
        if (ordering is null || ordering.SortBy == "createdAtUtc")
            return ordering?.SortDirection == "asc"
                ? query.OrderBy(u => u.CreatedAtUtc).ThenBy(u => u.Id)
                : query.OrderByDescending(u => u.CreatedAtUtc).ThenBy(u => u.Id);
        var values = ordering.Counts.Where(p => p.Value.Value(ordering.SortBy) > 0);
        var ascending = ordering.SortDirection == "asc";
        var ids = (ascending
            ? values.OrderBy(p => p.Value.Value(ordering.SortBy)).ThenBy(p => p.Key)
            : values.OrderByDescending(p => p.Value.Value(ordering.SortBy)).ThenBy(p => p.Key))
            .Select(p => p.Key).ToArray();
        // Both Contains and Array.IndexOf translate to parameterized PostgreSQL array operations.
        // All matching account users remain in the SQL query, including the complete zero-count tail.
        var grouped = ascending ? query.OrderBy(u => ids.Contains(u.Id)) : query.OrderByDescending(u => ids.Contains(u.Id));
        return grouped.ThenBy(u => Array.IndexOf(ids, u.Id)).ThenBy(u => u.Id);
    }

    public async Task<IReadOnlyDictionary<Guid, int>> GetRoasterActivityAsync(Guid[] publishedRoasterIds, CancellationToken ct)
    {
        // Publication dates come from Shops. Credit receipt/backfill time is deliberately irrelevant.
        var credits = dbContext.UserRoasterCredits.AsNoTracking().Where(c => publishedRoasterIds.Contains(c.RoasterId));
        return await credits.GroupBy(c => c.UserId).Select(g => new { UserId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(c => c.UserId, c => c.Count, ct);
    }

    internal IQueryable<User> BuildUsersQuery(
        string? search, string? role, UserActivityFilter? activity = null, DateTime? nowUtc = null)
    {
        IQueryable<User> query = dbContext.Users;

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            // Username and Email are value-converted properties. EF cannot translate their .Value
            // members in a predicate, so filter their mapped columns before composing the EF query.
            // strpos keeps % and _ literal, matching the previous Contains semantics.
            query = dbContext.Users.FromSqlInterpolated($"""
                SELECT * FROM "Users"
                WHERE strpos(lower("Username"), {term}) > 0
                   OR strpos(lower("Email"), {term}) > 0
                """);
        }

        query = query
            .AsNoTracking()
            .Include(u => u.Roles)
            .Include(u => u.PhotoMetadata);

        if (!string.IsNullOrWhiteSpace(role))
        {
            query = query.Where(u => u.Roles.Any(r => r.Name == role));
        }

        // Include revoked and expired sessions because they still record a past login or refresh.
        var now = nowUtc ?? DateTime.UtcNow;
        var last24Hours = now.AddDays(-1);
        var last7Days = now.AddDays(-7);
        var last30Days = now.AddDays(-30);
        return activity switch
        {
            UserActivityFilter.Last24Hours => query.Where(user => user.RefreshTokens.Any(token => token.CreatedAtUtc >= last24Hours)),
            UserActivityFilter.Last7Days => query.Where(user => user.RefreshTokens.Any(token => token.CreatedAtUtc >= last7Days)),
            UserActivityFilter.Last30Days => query.Where(user => user.RefreshTokens.Any(token => token.CreatedAtUtc >= last30Days)),
            UserActivityFilter.OlderThan30Days => query.Where(user => user.RefreshTokens.Any()
                && !user.RefreshTokens.Any(token => token.CreatedAtUtc >= last30Days)),
            UserActivityFilter.Unknown => query.Where(user => !user.RefreshTokens.Any()),
            _ => query
        };
    }

    public async Task<AdminUserStats> GetStatsAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var today = now.Date;

        // Keep the counters, provider buckets and activity on one snapshot during registrations and logins.
        await using var snapshot = dbContext.Database.IsNpgsql() && dbContext.Database.CurrentTransaction is null
            ? await dbContext.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct) : null;
        var users = await BuildUserStatsQuery(today).SingleOrDefaultAsync(ct);
        var credentials = await dbContext.Users
            .GroupBy(u => new { Provider = (u.Credentials.OAuthProvider ?? "").ToLower(), u.Credentials.EmailConfirmed })
            .Select(g => new { g.Key.Provider, g.Key.EmailConfirmed, Count = g.Count() })
            .ToArrayAsync(ct);
        var activity = await BuildActivityStatsQuery(now).SingleOrDefaultAsync(ct);
        var usersByRole = await dbContext.Users
            .SelectMany(u => u.Roles)
            .GroupBy(r => r.Name)
            .Select(g => new { Role = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Role, x => x.Count, ct);
        if (snapshot is not null) await snapshot.CommitAsync(ct);

        var total = users?.Total ?? 0;
        var deleted = users?.Deleted ?? 0;
        var blocked = users?.Blocked ?? 0;
        var google = credentials.Where(x => x.Provider is "google" or "googleprovider").Sum(x => x.Count);
        var apple = credentials.Where(x => x.Provider is "apple" or "appleprovider").Sum(x => x.Count);
        var email = credentials.Where(x => x.Provider == "").Sum(x => x.Count);
        return new AdminUserStats(
            TotalUsers: total,
            ActiveUsers: total - deleted - blocked,
            BlockedUsers: blocked,
            RegisteredToday: users?.RegisteredToday ?? 0,
            UsersByRole: usersByRole,
            DeletedUsers: deleted,
            DailyActiveUsers: activity?.Daily ?? 0,
            WeeklyActiveUsers: activity?.Weekly ?? 0,
            MonthlyActiveUsers: activity?.Monthly ?? 0,
            EmailConfirmedUsers: credentials.Where(x => x.EmailConfirmed).Sum(x => x.Count),
            GoogleUsers: google,
            AppleUsers: apple,
            EmailUsers: email,
            OtherAuthUsers: credentials.Sum(x => x.Count) - google - apple - email,
            Retention: new AdminUserRetentionStats(DateOnly.FromDateTime(today),
                new(users?.D1Eligible ?? 0, users?.D1Returned ?? 0),
                new(users?.D7Eligible ?? 0, users?.D7Returned ?? 0),
                new(users?.D30Eligible ?? 0, users?.D30Returned ?? 0),
                new(users?.AfterRegistrationEligible ?? 0, users?.AfterRegistrationReturned ?? 0)));
    }

    internal IQueryable<AdminUserStatsCounts> BuildUserStatsQuery(DateTime today)
    {
        var d1Cutoff = today.AddDays(-1);
        var d7Cutoff = today.AddDays(-7);
        var d30Cutoff = today.AddDays(-30);

        // Use fixed hours from UTC midnight, including across a change in the database time zone's UTC offset.
        // Keeping the token timestamp bare lets PostgreSQL use an index for the half-open ranges.
        return dbContext.Users.Select(u => new
        {
            u.CreatedAtUtc,
            u.IsSoftDelete,
            u.IsBlocked,
            D1Returned = u.CreatedAtUtc < d1Cutoff && u.RefreshTokens.Any(t =>
                t.CreatedAtUtc >= u.CreatedAtUtc.Date.AddHours(24) && t.CreatedAtUtc < u.CreatedAtUtc.Date.AddHours(48)),
            D7Returned = u.CreatedAtUtc < d7Cutoff && u.RefreshTokens.Any(t =>
                t.CreatedAtUtc >= u.CreatedAtUtc.Date.AddHours(7 * 24) && t.CreatedAtUtc < u.CreatedAtUtc.Date.AddHours(8 * 24)),
            D30Returned = u.CreatedAtUtc < d30Cutoff && u.RefreshTokens.Any(t =>
                t.CreatedAtUtc >= u.CreatedAtUtc.Date.AddHours(30 * 24) && t.CreatedAtUtc < u.CreatedAtUtc.Date.AddHours(31 * 24)),
            AfterRegistrationReturned = u.CreatedAtUtc < today && u.RefreshTokens.Any(t =>
                t.CreatedAtUtc >= u.CreatedAtUtc.Date.AddHours(24) && t.CreatedAtUtc < today)
        }).GroupBy(_ => 1).Select(g => new AdminUserStatsCounts(
            g.Count(),
            g.Count(u => u.IsSoftDelete),
            g.Count(u => u.IsBlocked && !u.IsSoftDelete),
            g.Count(u => u.CreatedAtUtc >= today),
            g.Count(u => u.CreatedAtUtc < d1Cutoff),
            g.Count(u => u.D1Returned),
            g.Count(u => u.CreatedAtUtc < d7Cutoff),
            g.Count(u => u.D7Returned),
            g.Count(u => u.CreatedAtUtc < d30Cutoff),
            g.Count(u => u.D30Returned),
            g.Count(u => u.CreatedAtUtc < today),
            g.Count(u => u.AfterRegistrationReturned)));
    }

    internal IQueryable<AdminUserActivityCounts> BuildActivityStatsQuery(DateTime now)
    {
        var dailyCutoff = now.AddDays(-1);
        var weeklyCutoff = now.AddDays(-7);
        var monthlyCutoff = now.AddDays(-30);

        // Revoked and expired tokens still record activity. Each user contributes once per window.
        return dbContext.RefreshTokens.Where(t => t.CreatedAtUtc >= monthlyCutoff)
            .GroupBy(t => t.UserId)
            .Select(g => g.Max(t => t.CreatedAtUtc))
            .GroupBy(_ => 1)
            .Select(g => new AdminUserActivityCounts(
                g.Count(lastActive => lastActive >= dailyCutoff),
                g.Count(lastActive => lastActive >= weeklyCutoff),
                g.Count()));
    }

    public async Task<IReadOnlyDictionary<DateOnly, int>> GetNewUsersPerDayAsync(
        DateTime fromUtcDate,
        CancellationToken ct = default)
    {
        var rows = await dbContext.Users
            .AsNoTracking()
            .Where(u => u.CreatedAtUtc >= fromUtcDate)
            .GroupBy(u => u.CreatedAtUtc.Date)
            .Select(g => new { Day = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        return rows.ToDictionary(r => DateOnly.FromDateTime(r.Day), r => r.Count);
    }

    public async Task<IReadOnlyDictionary<DateOnly, int>> GetDailyActiveUsersPerDayAsync(
        DateTime fromUtcDate,
        CancellationToken ct = default)
    {
        // shortcut: history depends on retained refresh tokens, use daily aggregates if session/account deletion must not change it.
        var rows = await dbContext.RefreshTokens
            .AsNoTracking()
            .Where(t => t.CreatedAtUtc >= fromUtcDate)
            .GroupBy(t => t.CreatedAtUtc.Date)
            .Select(g => new { Day = g.Key, Count = g.Select(t => t.UserId).Distinct().Count() })
            .ToListAsync(ct);

        return rows.ToDictionary(r => DateOnly.FromDateTime(r.Day), r => r.Count);
    }
}
