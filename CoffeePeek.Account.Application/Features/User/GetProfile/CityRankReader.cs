using CoffeePeek.Account.Application.Common.Interfaces;

namespace CoffeePeek.Account.Application.Features.User.GetProfile;

/// <summary>Place in the author's city by distinct days with accepted check-ins this month; equal days share a place.</summary>
public sealed class CityRankReader(ICheckInMonthLeadersClient leaders, ICityResidentsQuery residents)
{
    public async Task<int?> ReadAsync(Guid userId, string? city, CancellationToken ct)
    {
        if (city is null) return null;
        var month = await leaders.ReadAsync(userId, ct);
        if (month.Days == 0) return null;
        return 1 + await residents.CountAsync(city, month.AheadUserIds, ct);
    }
}
