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
        services.AddScoped<ILoyaltyDrinkEligibility, CoffeePeek.Shops.Persistance.Menu.LoyaltyDrinkEligibility>();
        services.AddScoped<ILoyaltyShopDirectory, LoyaltyShopDirectory>();
        services.AddScoped<LoyaltyProgramStore>();
        services.AddScoped<ILoyaltyProgramWriter>(sp => sp.GetRequiredService<LoyaltyProgramStore>());
        services.AddScoped<ILoyaltyProgramReader>(sp => sp.GetRequiredService<LoyaltyProgramStore>());
        services.AddScoped<LoyaltyPresentationStore>();
        services.AddScoped<ILoyaltyVisitStore, LoyaltyVisitStore>();
        services.AddScoped<ILoyaltyBaristaStore, LoyaltyBaristaStore>();
        services.AddScoped<ILoyaltyPrivacyStore, LoyaltyPrivacyStore>();
        services.TryAddSingleton(new LoyaltyOrderLimits());
        services.AddScoped<ILoyaltyOrderStore, LoyaltyOrderStore>();
        services.AddScoped<ILoyaltyPresentationStore>(sp => sp.GetRequiredService<LoyaltyPresentationStore>());
        services.AddScoped<ILoyaltyPresentationBinding>(sp => sp.GetRequiredService<LoyaltyPresentationStore>());
        return services;
    }
}
