using CoffeePeek.Shops.Application.Features.Attribution;
using CoffeePeek.Shops.Persistance.Attribution;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
namespace CoffeePeek.Shops.Persistance.Modules;
/// <summary>Composition root for the attribution write boundary.</summary>
public static class AttributionModule
{
    public static IServiceCollection AddAttributionModule(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<AttributionSecrets>();
        services.AddScoped<IAttributionOutboxStore, AttributionOutboxStore>();
        services.AddScoped<IAttributionRetentionStore, AttributionRetentionStore>();
        services.AddScoped<AttributionStore>();
        services.AddScoped<IAttributionStore>(sp => sp.GetRequiredService<AttributionStore>());
        services.AddScoped<IAttributionPrivacyStore>(sp => sp.GetRequiredService<AttributionStore>());
        services.AddScoped<IAttributionDestinationResolver, AttributionDestinationResolver>();
        services.AddOptions<AttributionOptions>().BindConfiguration("Attribution")
            .Validate(o => Uri.TryCreate(o.PublicBaseUrl, UriKind.Absolute, out var u) && u.Scheme == "https" && u.UserInfo.Length == 0 && u.AbsolutePath == "/" && u.Query.Length == 0 && u.Fragment.Length == 0, "Attribution public origin must be a plain HTTPS origin.")
            .Validate(o => o.ObserverLeaseHours == 24 && o.EvidenceDays == 30, "Attribution v1 requires a 24h lease and 30-day evidence.")
            .Validate(o => o.GuestPlatforms.All(x => x is "web" or "android" or "ios"), "Invalid attribution guest platform.").ValidateOnStart();
        return services;
    }
}
