using CoffeePeek.Shops.Application.Features.Discovery;
using CoffeePeek.Shops.Persistance.Discovery;
using Microsoft.Extensions.DependencyInjection;

namespace CoffeePeek.Shops.Persistance.Modules;

public static class DiscoveryModule
{
    public static IServiceCollection AddDiscoveryModule(this IServiceCollection services)
    {
        services.AddScoped<IDiscoveryQueryStore, DiscoveryQueryStore>();
        services.AddScoped<IDiscoveryFavoritesStore, DiscoveryFavoritesStore>();
        services.AddScoped<IWantToTryStore, WantToTryStore>();
        services.AddScoped<IFavoriteCollectionsStore, FavoriteCollectionsStore>();
        services.AddScoped<ISavedCollectionsStore, SavedCollectionsStore>();
        services.AddScoped<CoffeePeek.Shops.Application.Features.EditorialCollections.IEditorialCollectionsStore, CoffeePeek.Shops.Persistance.EditorialCollections.EditorialCollectionsStore>();
        return services;
    }
}
