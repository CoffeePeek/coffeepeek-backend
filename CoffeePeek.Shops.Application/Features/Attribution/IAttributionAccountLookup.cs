using CoffeePeek.Contract.Dtos.Attribution;
namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>Account-owned read port; no access to another service's database.</summary>
public interface IAttributionAccountLookup
{
    Task<AttributionAccountDto?> GetAsync(Guid userId, CancellationToken ct);
}
