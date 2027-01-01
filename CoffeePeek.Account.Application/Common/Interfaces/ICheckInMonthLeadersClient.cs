using CoffeePeek.Contract.Dtos.CheckIns;

namespace CoffeePeek.Account.Application.Common.Interfaces;

public interface ICheckInMonthLeadersClient
{
    Task<CheckInMonthLeadersDto> ReadAsync(Guid userId, CancellationToken ct);
}
