using CoffeePeek.Contract.Dtos.CheckIns;

namespace CoffeePeek.Shops.Application.Features.CheckIn;

public interface ICheckInStreakReader
{
    Task<CheckInStreakDto> ReadAsync(Guid userId, string timeZone, CancellationToken ct);

    /// <summary>One query for every user; the result has an entry for each requested id.</summary>
    Task<IReadOnlyDictionary<Guid, CheckInStreakDto>> ReadManyAsync(IReadOnlyCollection<Guid> userIds, TimeZoneInfo zone, CancellationToken ct);
}
