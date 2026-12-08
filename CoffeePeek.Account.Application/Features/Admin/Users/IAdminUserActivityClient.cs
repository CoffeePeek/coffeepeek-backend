using CoffeePeek.Account.Domain.Entities.UserAggregate;

namespace CoffeePeek.Account.Application.Features.Admin.Users;

public interface IAdminUserActivityClient
{
    Task<AdminUserActivitySnapshot> GetAsync(AdminUserActivityPeriod period, CancellationToken ct);
}
