using CoffeePeek.Account.Domain.Entities.UserAggregate;

namespace CoffeePeek.Account.Domain.Services;

public interface IExternalAuthService
{
    Task<(User Account, bool AccountCreated)> GetOrCreate(string email, string provider, string providerId, CancellationToken ct);
}