using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Shared.Kernel.Response;

namespace CoffeePeek.Account.Application.Features.Admin.Users;

public static class GetAdminUsersHandler
{
    public static async Task<Response<GetAdminUsersResponse>> Handle(
        GetAdminUsersQuery query,
        IAdminUserQueryRepository repository,
        IMediaUrlProvider mediaUrlProvider,
        IAdminUserActivityClient activityClient,
        TimeProvider clock,
        CancellationToken ct)
    {
        var period = AdminUserActivityPeriod.Create(query.Period, query.Date, clock.GetUtcNow());
        var snapshot = await activityClient.GetAsync(period, ct);
        var counts = new Dictionary<Guid, AdminUserActivityCounts>(snapshot.Counts);
        var roasters = await repository.GetRoasterActivityAsync(snapshot.PublishedRoasterIds, ct);
        foreach (var row in roasters)
        {
            var existing = counts.GetValueOrDefault(row.Key) ?? new AdminUserActivityCounts();
            counts[row.Key] = existing with { AddedRoasters = row.Value };
        }
        var (items, totalCount) = await repository.GetUsersAsync(
            query.Page, query.PageSize, query.Search, query.Role, query.Activity, ct,
            new(query.SortBy, query.SortDirection, counts));

        var users = items.Select(u => MapUser(u, mediaUrlProvider) with
            { Activity = counts.GetValueOrDefault(u.User.Id) ?? new AdminUserActivityCounts() }).ToArray();
        var totalPages = (int)Math.Ceiling(totalCount / (double)query.PageSize);

        return Response<GetAdminUsersResponse>.Success(new GetAdminUsersResponse(
            users,
            totalCount,
            totalPages,
            query.Page,
            query.PageSize, period));
    }

    private static AdminUserResponse MapUser(AdminUserListItem item, IMediaUrlProvider mediaUrlProvider)
    {
        var user = item.User;
        return new AdminUserResponse(
            user.Id,
            user.Username.Value,
            user.Credentials.Email.Value,
            user.CreatedAtUtc,
            user.About,
            user.PhotoMetadata != null
                ? mediaUrlProvider.BuildAvatarUrl(user.PhotoMetadata.StorageKey)
                : null,
            user.Statistics.CheckInCount,
            user.Statistics.AddedShopsCount,
            user.Roles.Select(r => r.Name).ToArray(),
            user.IsBlocked || user.IsSoftDelete,
            item.LastActiveAtUtc);
    }
}
