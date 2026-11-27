using CoffeePeek.Contract.Dtos.Attribution;
namespace CoffeePeek.Account.Application.Features.Analytics;

public interface IAttributionAccountReader
{
    Task<AttributionAccountDto?> GetAsync(Guid userId, CancellationToken ct);
}
