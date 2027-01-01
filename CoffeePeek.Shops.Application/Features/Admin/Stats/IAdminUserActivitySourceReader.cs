using CoffeePeek.Contract.Dtos.Admin;

namespace CoffeePeek.Shops.Application.Features.Admin.Stats;

public interface IAdminUserActivitySourceReader
{
    Task<AdminUserActivitySourceDto> ReadAsync(DateTime? fromUtc, DateTime toUtc, CancellationToken ct);

    /// <summary>Accepted public check-ins by visit time and added shops that are not hidden.</summary>
    Task<AdminUserActivitySourceDto> ReadPublicAsync(DateTime? fromUtc, DateTime toUtc, CancellationToken ct);
}
