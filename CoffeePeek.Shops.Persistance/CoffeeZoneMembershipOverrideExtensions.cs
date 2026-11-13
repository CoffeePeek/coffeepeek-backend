using CoffeePeek.Shops.Domain.Aggregates.CoffeeZoneAggregate;

namespace CoffeePeek.Shops.Persistance;

internal static class CoffeeZoneMembershipOverrideExtensions
{
    extension(IReadOnlyDictionary<(Guid ZoneId, Guid ShopId), CoffeeZoneMembershipOverride> overrides)
    {
        public CoffeeZoneMembershipOverride? this[Guid zoneId, Guid shopId] =>
            overrides.GetValueOrDefault((zoneId, shopId));
    }
}
