using CoffeePeek.Contract.Dtos.Admin;

namespace CoffeePeek.Shops.Application.Features.Admin.Stats;

public interface IAdminUserActivitySourceReader
{
    Task<AdminUserActivitySourceDto> ReadAsync(DateTime? fromUtc, DateTime toUtc, CancellationToken ct);
}
