using CoffeePeek.Contract.Dtos.CheckIns;

namespace CoffeePeek.Shops.Application.Features.Profiles;

public interface ICheckInMonthLeadersReader
{
    Task<CheckInMonthLeadersDto> ReadAsync(Guid userId, CancellationToken ct);
}
