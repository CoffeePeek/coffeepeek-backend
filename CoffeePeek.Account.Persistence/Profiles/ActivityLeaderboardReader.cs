using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Account.Application.Features.Admin.Users;
using CoffeePeek.Account.Domain;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Persistence.Configuration;
using CoffeePeek.Contract.Dtos.Profiles;
using CoffeePeek.Contract.Dtos.PublicAddresses;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace CoffeePeek.Account.Persistence.Profiles;

public sealed class ActivityLeaderboardReader(AccountDbContext db, IAdminUserActivityClient activity, IAdminUserQueryRepository roasters,
    IUserBlockStore blocks, IMemoryCache cache, IOptions<MediaPublicUrlOptions> mediaOptions, TimeProvider time) : IActivityLeaderboardReader
{
    private const int MaxItems = 100;
    // The counts cross two services and are also read on every profile view.
    private static readonly TimeSpan CountsLifetime = TimeSpan.FromMinutes(1);

    public async Task<ActivityLeaderboardDto> ReadAsync(string period, string? city, Guid? viewerId, CancellationToken ct)
    {
        city = city?.Trim();
        if (city is { Length: 0 or > BusinessConstants.MaxProfileCityLength })
            throw new ValidationException($"City must be 1–{BusinessConstants.MaxProfileCityLength} characters.");
        var range = AdminUserActivityPeriod.Create(period, null, time.GetUtcNow());
        var ranked = await RankAsync(range, city, ct);
        // Hidden people keep their places, so a rank is the same for every viewer.
        var hidden = viewerId is { } viewer ? (await blocks.ExcludedUserIdsAsync(viewer, ct)).ToHashSet() : [];
        return new(range.Period, range.StartsAtUtc, range.EndsAtUtc, ranked.Length,
            ranked.Where(r => !hidden.Contains(r.UserId)).Take(MaxItems).Select(r => r.Row).ToArray(),
            ranked.FirstOrDefault(r => r.UserId == viewerId)?.Row);
    }

    public async Task<int?> ReadCityRankAsync(Guid userId, string? city, CancellationToken ct)
    {
        if (city is null) return null;
        var ranked = await RankAsync(AdminUserActivityPeriod.Create("month", null, time.GetUtcNow()), city, ct);
        return ranked.FirstOrDefault(r => r.UserId == userId)?.Row.Rank;
    }

    private async Task<Ranked[]> RankAsync(AdminUserActivityPeriod period, string? city, CancellationToken ct)
    {
        var counts = (await cache.GetOrCreateAsync(("activity-leaderboard", period.Period, period.StartsAtUtc), entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CountsLifetime;
            return CountAsync(period, ct);
        }))!;
        var ids = counts.Keys.ToArray();
        var people = await db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.Id) && !u.IsBlocked && !u.IsSoftDelete && u.PublicSlug != null && (city == null || u.City != null))
            .Select(u => new
            {
                u.Id, u.Username, u.City, u.PublicSlug, u.SlugRevision,
                StorageKey = u.PhotoMetadata != null ? u.PhotoMetadata.StorageKey : null
            }).ToArrayAsync(ct);
        var media = mediaOptions.Value;
        var (rank, previous) = (0, 0);
        // City is compared here: PostgreSQL lower() leaves Cyrillic as is under the C locale.
        return people.Where(p => city is null || string.Equals(p.City, city, StringComparison.OrdinalIgnoreCase))
            .Select(p => (Person: p, Counts: counts[p.Id], Actions: Actions(counts[p.Id])))
            .OrderByDescending(x => x.Actions).ThenBy(x => x.Person.Username.Value, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Person.Id)
            .Select((x, index) =>
            {
                if (x.Actions != previous) (rank, previous) = (index + 1, x.Actions);
                return new Ranked(x.Person.Id, new(rank, x.Person.Username.Value,
                    MediaStorageUrlBuilder.BuildPublicUrl(media.PublicEndpoint, media.AvatarBucketName, x.Person.StorageKey),
                    new PublicAddressDto(x.Person.PublicSlug!, "/users/" + x.Person.PublicSlug, x.Person.SlugRevision),
                    x.Actions, x.Counts.HomeCheckIns + x.Counts.ShopCheckIns, x.Counts.AddedShops + x.Counts.AddedRoasters, x.Counts.Edits));
            }).ToArray();
    }

    private async Task<Dictionary<Guid, AdminUserActivityCounts>> CountAsync(AdminUserActivityPeriod period, CancellationToken ct)
    {
        var snapshot = await activity.GetPublicAsync(period, ct);
        var counts = new Dictionary<Guid, AdminUserActivityCounts>(snapshot.Counts);
        foreach (var (userId, added) in await roasters.GetRoasterActivityAsync(snapshot.PublishedRoasterIds, ct))
            counts[userId] = (counts.GetValueOrDefault(userId) ?? new()) with { AddedRoasters = added };
        return counts.Where(c => Actions(c.Value) > 0).ToDictionary();
    }

    private static int Actions(AdminUserActivityCounts c) => c.HomeCheckIns + c.ShopCheckIns + c.AddedShops + c.AddedRoasters + c.Edits;

    private sealed record Ranked(Guid UserId, ActivityLeaderboardRowDto Row);
}
