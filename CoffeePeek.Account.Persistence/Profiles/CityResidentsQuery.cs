using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Account.Persistence.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Account.Persistence.Profiles;

public sealed class CityResidentsQuery(AccountDbContext db) : ICityResidentsQuery
{
    public async Task<int> CountAsync(string city, IReadOnlyCollection<Guid> userIds, CancellationToken ct)
    {
        if (userIds.Count == 0) return 0;
        var cities = await db.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id) && !u.IsBlocked && !u.IsSoftDelete && u.City != null)
            .Select(u => u.City).ToArrayAsync(ct);
        // Compared here: PostgreSQL lower() leaves Cyrillic as is under the C locale.
        return cities.Count(c => string.Equals(c, city, StringComparison.OrdinalIgnoreCase));
    }
}
