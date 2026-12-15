using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.Moderation.Infrastructure.Shops;
using CoffeePeek.Moderation.Infrastructure.Notifications;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Extentions;
using CoffeePeek.Shared.Web.Geocoding;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;

namespace CoffeePeek.Moderation.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        services.AddHttpClient("shops-menu-catalog", client =>
        {
            client.BaseAddress = new Uri($"http://{AppResources.ShopsService}");
            client.Timeout = TimeSpan.FromSeconds(5);
        }).RemoveAllResilienceHandlers();
        services.AddScoped<IMenuDrinkCatalog, ShopsMenuDrinkCatalog>();
        services.AddOptions<TelegramModerationOptions>()
            .BindConfiguration("TelegramModeration")
            .Validate(options => string.IsNullOrWhiteSpace(options.BotToken) == string.IsNullOrWhiteSpace(options.ChatId),
                "Telegram moderation bot token and chat ID must be configured together.")
            .Validate(options => string.IsNullOrWhiteSpace(options.RelayUrl) ||
                (Uri.TryCreate(options.RelayUrl, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
                 string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment)),
                "Telegram moderation relay URL must be an absolute HTTPS URL without credentials, query, or fragment.")
            .Validate(options => Uri.TryCreate(options.AdminBaseUrl, UriKind.Absolute, out var uri) &&
                uri.Scheme == Uri.UriSchemeHttps && string.IsNullOrEmpty(uri.UserInfo) &&
                string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment),
                "Telegram moderation admin URL must be an absolute HTTPS URL without credentials, query, or fragment.")
            .Validate(options => options.MiniAppPath is "" or "/telegram",
                "Telegram moderation Mini App path must be empty or /telegram.")
            .ValidateOnStart();
        services.AddHttpClient<TelegramShopNameClient>(client =>
            {
                client.BaseAddress = new Uri($"http://{AppResources.ShopsService}");
                client.Timeout = TimeSpan.FromSeconds(2);
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false })
            .RemoveAllResilienceHandlers();
        services.AddHttpClient<TelegramModerationClient>(client =>
            {
                client.BaseAddress = new Uri("https://api.telegram.org/");
                client.Timeout = TimeSpan.FromSeconds(35);
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(5),
                PooledConnectionLifetime = TimeSpan.FromMinutes(5), PooledConnectionIdleTimeout = TimeSpan.FromMinutes(1)
            })
            .RemoveAllLoggers()
            .RemoveAllResilienceHandlers();
        services.AddHttpClient<TelegramCheckInPhotoClient>(client =>
        {
            client.BaseAddress = new Uri($"http://{AppResources.MediaService}");
            client.Timeout = TimeSpan.FromSeconds(20);
        });

        services.AddYandexGeocoding();

        services.AddHttpClient("shops-roaster-lookup", client =>
        {
            client.BaseAddress = new Uri($"http://{AppResources.ShopsService}");
            // This client is on interactive submit paths; a slow Shops lookup must fail promptly.
            client.Timeout = TimeSpan.FromSeconds(5);
        });
        services.AddHttpClient<ICurrentCheckInsClient, CurrentCheckInsClient>(client =>
        {
            client.BaseAddress = new Uri($"http://{AppResources.ShopsService}");
            client.Timeout = TimeSpan.FromSeconds(5);
        });
        services.AddScoped<IRoasterExistenceLookup, ShopsRoasterExistenceLookup>();
        services.AddScoped<ICityNameLookup, ShopsCityNameLookup>();
        services.AddScoped<CoffeePeek.Shared.Auth.PublicAddressHttpClient>();
        services.AddScoped<IShopShelfPreflight, ShopShelfPreflight>();
        services.AddScoped<IOwnerEditorialShopPreflight, OwnerEditorialShopPreflight>();
        services.AddScoped<IPublicAddressLookup, ShopsPublicAddressLookup>();


        return services;
    }
}
