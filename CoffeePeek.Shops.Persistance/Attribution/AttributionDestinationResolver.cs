using CoffeePeek.Contract.Dtos.Attribution;
using CoffeePeek.Shops.Application.Features.Attribution;
using CoffeePeek.Shops.Application.PublicAddresses;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;
using CheckIn = CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate.CheckIn;
using CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate;
namespace CoffeePeek.Shops.Persistance.Attribution;
/// <summary>Read-only adapter to owning public-address and Community boundaries.</summary>
public sealed class AttributionDestinationResolver(ShopsDbContext db, IPublicAddressService addresses, PublicAddressHttpClient users) : IAttributionDestinationResolver
{
    public async Task<string> ResolveAsync(AttributionDestinationDto destination, CancellationToken ct)
    {
        AttributionRules.Destination(destination);
        if (destination.Kind == "home")
            return "/";
        if (destination.Kind == "catalog")
            return "/" + destination.Catalog;
        if (destination.Kind == "entity")
        {
            var address = destination.EntityType == "user" ? await users.ResolveAsync("account-user-lookup", "users", destination.Slug!, ct) :
                await addresses.ResolveAsync(destination.EntityType switch
                {
                    "coffee_shop" => PublicAddressKind.CoffeeShop,
                    "roaster" => PublicAddressKind.Roaster,
                    _ => PublicAddressKind.CoffeeProduct
                }, destination.Slug!, ct);
            if (address is null)
                throw new AttributionException("Destination is not publicly available.", 404, "RESOURCE_NOT_FOUND");
            return address.CanonicalPath;
        }
        if (destination.Kind == "check_in" && await db.Set<CheckIn>().AsNoTracking().AnyAsync(c => c.Id == destination.Id && c.Visibility == CheckInVisibility.Public && c.ModerationState == CheckInModerationState.Approved, ct))
            return $"/check-ins/{destination.Id}";
        // Existing collections use opaque IDs/private tokens; v1 must not treat those as public slugs.
        throw new AttributionException("Destination is not publicly available.", 404, "RESOURCE_NOT_FOUND");
    }
}
