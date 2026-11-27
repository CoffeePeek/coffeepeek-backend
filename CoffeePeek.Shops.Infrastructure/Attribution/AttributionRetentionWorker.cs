using CoffeePeek.Shops.Application.Features.Attribution;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
namespace CoffeePeek.Shops.Infrastructure.Attribution;

public sealed class AttributionRetentionWorker(IServiceScopeFactory scopes, IOptions<AttributionRetentionOptions> options,
    TimeProvider clock, ILogger<AttributionRetentionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (options.Value.Enabled)
                {
                    for (var i = 0; i < Math.Clamp(options.Value.MaxBatchesPerCycle, 1, 100); i++)
                    {
                        await using var scope = scopes.CreateAsyncScope();
                        var count = await scope.ServiceProvider.GetRequiredService<IAttributionRetentionStore>().RunBatchAsync(options.Value.BatchSize, stoppingToken);
                        AttributionDeliveryTelemetry.Retention(count);
                        if (count == 0)
                            break;
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                AttributionDeliveryTelemetry.WorkerFailure("retention");
                logger.LogWarning("Attribution retention cycle failed with {ErrorType}", ex.GetType().Name);
            }
            try
            {
                await Task.Delay(TimeSpan.FromMinutes(Math.Clamp(options.Value.PollMinutes, 1, 1440)), clock, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }
}
