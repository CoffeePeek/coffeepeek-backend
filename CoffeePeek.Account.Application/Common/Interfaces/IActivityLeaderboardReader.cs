using CoffeePeek.Contract.Dtos.Profiles;

namespace CoffeePeek.Account.Application.Common.Interfaces;

public interface IActivityLeaderboardReader
{
    /// <param name="period">week, month or all.</param>
    /// <param name="city">Profile city, ignoring letter case; null for everyone.</param>
    Task<ActivityLeaderboardDto> ReadAsync(string period, string? city, Guid? viewerId, CancellationToken ct);

    /// <summary>The person's place in their city this month; null without a city or public actions.</summary>
    Task<int?> ReadCityRankAsync(Guid userId, string? city, CancellationToken ct);
}
