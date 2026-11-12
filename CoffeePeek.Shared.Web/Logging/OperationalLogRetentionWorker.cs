using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CoffeePeek.Shared.Web.Logging;

/// <summary>Prunes old files at startup and hourly, including when no new events are written.</summary>
public sealed class OperationalLogRetentionWorker(
    OperationalLogArchive archive,
    string service,
    TimeProvider timeProvider,
    ILogger<OperationalLogRetentionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Prune();
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1), timeProvider);
        while (await timer.WaitForNextTickAsync(stoppingToken))
            Prune();
    }

    private void Prune()
    {
        try
        {
            var removed = archive.PruneExpiredFiles(service, timeProvider.GetUtcNow());
            if (removed > 0)
                logger.LogInformation("Removed {Count} expired operational log files for {Service}", removed, service);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not prune expired operational logs for {Service}", service);
        }
    }
}
