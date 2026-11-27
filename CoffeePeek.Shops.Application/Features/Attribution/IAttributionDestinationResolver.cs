using CoffeePeek.Contract.Dtos.Attribution;
namespace CoffeePeek.Shops.Application.Features.Attribution;

public interface IAttributionDestinationResolver
{
    Task<string> ResolveAsync(AttributionDestinationDto destination, CancellationToken ct);
}
