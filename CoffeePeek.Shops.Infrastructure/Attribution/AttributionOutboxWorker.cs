using CoffeePeek.Shops.Application.Features.Attribution;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
namespace CoffeePeek.Shops.Infrastructure.Attribution;

public sealed class AttributionOutboxWorker(IServiceScopeFactory scopes, IOptions<AttributionDeliveryOptions> options,
    IHostEnvironment environment, TimeProvider clock, ILogger<AttributionOutboxWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.TryGetEndpoint(out _) && !environment.IsProduction())
            logger.LogWarning("AttributionDelivery__Host/AttributionDelivery__ProjectToken variable required by PostHog is missing or un-configured, this causes events to be silently missed. This error stops appearing once AttributionDelivery__Host/AttributionDelivery__ProjectToken is configured");
        var nextSample = DateTimeOffset.MinValue;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<AttributionOutboxDispatcher>().RunOnceAsync(stoppingToken);
                if (clock.GetUtcNow() >= nextSample)
                {
                    var status = await scope.ServiceProvider.GetRequiredService<IAttributionOutboxStore>().StatusAsync(stoppingToken);
                    AttributionDeliveryTelemetry.Sample(status, clock.GetUtcNow(), options.Value.Enabled && options.Value.TryGetEndpoint(out _));
                    nextSample = clock.GetUtcNow().AddSeconds(30);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                AttributionDeliveryTelemetry.WorkerFailure("delivery");
                logger.LogWarning("Attribution delivery cycle failed with {ErrorType}; leased work remains recoverable", ex.GetType().Name);
            }
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(options.Value.PollSeconds, 1, 60)), clock, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }
}
