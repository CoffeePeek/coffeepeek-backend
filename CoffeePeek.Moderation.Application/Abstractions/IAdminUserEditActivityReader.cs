using CoffeePeek.Contract.Dtos.Admin;

namespace CoffeePeek.Moderation.Application.Abstractions;

public interface IAdminUserEditActivityReader
{
    Task<AdminUserActivityCountsDto[]> ReadAsync(Guid[] appliedRequestIds, CancellationToken ct);
}
