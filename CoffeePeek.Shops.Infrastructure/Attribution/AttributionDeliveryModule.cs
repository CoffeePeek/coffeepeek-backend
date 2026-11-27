using CoffeePeek.Shops.Application.Features.Attribution;
using Microsoft.Extensions.DependencyInjection;
namespace CoffeePeek.Shops.Infrastructure.Attribution;

public static class AttributionDeliveryModule
{
    public static IServiceCollection AddAttributionDelivery(this IServiceCollection services)
    {
        services.AddOptions<AttributionDeliveryOptions>().BindConfiguration("AttributionDelivery");
        services.AddOptions<AttributionRetentionOptions>().BindConfiguration("AttributionRetention");
        services.AddHttpClient(AttributionCaptureClient.HttpClientName, (sp, client) =>
            client.Timeout = TimeSpan.FromSeconds(Math.Clamp(sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<AttributionDeliveryOptions>>().Value.RequestTimeoutSeconds, 1, 30)))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false })
            .RemoveAllLoggers().RemoveAllResilienceHandlers();
        services.AddScoped<IAttributionCaptureClient, AttributionCaptureClient>();
        services.AddScoped<AttributionOutboxDispatcher>();
        services.AddHostedService<AttributionOutboxWorker>();
        services.AddHostedService<AttributionRetentionWorker>();
        return services;
    }
}
