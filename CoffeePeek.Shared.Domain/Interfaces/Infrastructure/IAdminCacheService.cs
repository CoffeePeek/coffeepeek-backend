namespace CoffeePeek.Shared.Domain.Interfaces.Infrastructure;

/// <summary>
/// Explicit administrator operations. Unlike <see cref="ICacheService"/>, an unavailable cache is an error
/// (<c>ServiceUnavailableException</c>, 503) and never looks like an empty result.
/// </summary>
public interface IAdminCacheService
{
    Task RemoveAsync(CacheKey key, CancellationToken ct);
    /// <returns>How many keys were deleted, which can be fewer than were found.</returns>
    Task<int> RemoveByPatternAsync(string pattern, CancellationToken ct);
    Task<IReadOnlyList<string>> GetKeysAsync(string pattern, int limit, CancellationToken ct);
}
