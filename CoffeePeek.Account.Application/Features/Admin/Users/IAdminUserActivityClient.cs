using CoffeePeek.Account.Domain.Entities.UserAggregate;

namespace CoffeePeek.Account.Application.Features.Admin.Users;

public interface IAdminUserActivityClient
{
    Task<AdminUserActivitySnapshot> GetAsync(AdminUserActivityPeriod period, CancellationToken ct);

    /// <summary>Only what everyone can see: accepted public check-ins by visit time and shops that are not hidden.</summary>
    Task<AdminUserActivitySnapshot> GetPublicAsync(AdminUserActivityPeriod period, CancellationToken ct);
}
