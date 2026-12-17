using CoffeePeek.MediaService.Configuration;
using Microsoft.Extensions.Options;

namespace CoffeePeek.MediaService.Services.CoffeeCutouts;

public sealed class CoffeeCutoutWorker(IServiceScopeFactory scopes, IOptions<CoffeeCutoutOptions> options,
    ILogger<CoffeeCutoutWorker> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => !options.Value.Enabled
        ? Task.CompletedTask
        : Task.WhenAll(Enumerable.Range(0, options.Value.Concurrency).Select(_ => RunAsync(stoppingToken)));

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var jobs = scope.ServiceProvider.GetRequiredService<CoffeeCutoutJobs>();
                var job = await jobs.ClaimAsync(ct);
                if (job is not null)
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(TimeSpan.FromSeconds(options.Value.AttemptTimeoutSeconds));
                    try
                    {
                        if (job.Attempts > options.Value.MaxAttempts)
                            await jobs.CompleteAsync(job, null, null, "Failed", "attempts_exhausted", timeout.Token);
                        else await scope.ServiceProvider.GetRequiredService<CoffeeCutoutProcessor>().ProcessAsync(job, timeout.Token);
                    }
                    catch (CoffeeSegmenterBusyException) when (!ct.IsCancellationRequested)
                    {
                        await jobs.DeferBusyAsync(job, TimeSpan.FromSeconds(5), ct);
                        logger.LogWarning("Coffee cutout segmenter busy; deferred {JobId} without consuming an attempt.", job.Id);
                    }
                    catch (Exception error) when (!ct.IsCancellationRequested && error is not OutOfMemoryException)
                    {
                        await jobs.FailAsync(job, error is InvalidDataException ? "invalid_image" : "processor_unavailable",
                            error is InvalidDataException, ct);
                        logger.LogWarning("Coffee cutout attempt failed; persisted retry or fallback for {JobId}.", job.Id);
                    }
                    continue;
                }
            }
            catch (Exception error) when (!ct.IsCancellationRequested && error is not OutOfMemoryException)
            {
                logger.LogWarning("Coffee cutout queue unavailable; retrying.");
            }
            await Task.Delay(TimeSpan.FromSeconds(3), ct);
        }
    }
}
