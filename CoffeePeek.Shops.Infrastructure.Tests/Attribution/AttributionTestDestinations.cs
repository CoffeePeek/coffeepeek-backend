using CoffeePeek.Contract.Dtos.Attribution;
using CoffeePeek.Shops.Application.Features.Attribution;
namespace CoffeePeek.Shops.Infrastructure.Tests.Attribution;

internal sealed class AttributionTestDestinations : IAttributionDestinationResolver
{
    public bool Available { get; set; } = true;
    public Task<string> ResolveAsync(AttributionDestinationDto destination, CancellationToken ct)
    {
        AttributionRules.Destination(destination);
        if (!Available)
            throw new AttributionException("Destination unavailable.", 404, "RESOURCE_NOT_FOUND");
        return Task.FromResult(destination.Kind == "home" ? "/" : "/shops");
    }
}
