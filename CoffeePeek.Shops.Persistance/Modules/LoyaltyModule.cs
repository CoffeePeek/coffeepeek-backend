using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Persistance.Loyalty;
using CoffeePeek.Shops.Persistance.Ownership;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
namespace CoffeePeek.Shops.Persistance.Modules;
public static class LoyaltyModule
{
    public static IServiceCollection AddLoyaltyModule(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<ILoyaltyShopAccess, LoyaltyShopAccess>();
        services.AddScoped<LoyaltyAccessStore>();
        services.AddScoped<ILoyaltyAccessStore>(sp => sp.GetRequiredService<LoyaltyAccessStore>());
        services.AddScoped<ILoyaltyWorkAuthorization>(sp => sp.GetRequiredService<LoyaltyAccessStore>());
        return services;
    }
}
