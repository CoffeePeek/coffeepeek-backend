using CoffeePeek.Contract.Dtos.CheckIns;

namespace CoffeePeek.Shops.Application.Features.CheckIn;

public interface ICheckInStreakReader
{
    Task<CheckInStreakDto> ReadAsync(Guid userId, string timeZone, CancellationToken ct);
}
