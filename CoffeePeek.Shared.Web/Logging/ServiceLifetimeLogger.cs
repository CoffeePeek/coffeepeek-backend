using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CoffeePeek.Shared.Web.Logging;

/// <summary>Marks releases and restarts in the archive, so failures can be matched to a version.</summary>
internal sealed class ServiceLifetimeLogger(IHostApplicationLifetime lifetime, IConfiguration configuration,
    ILogger<ServiceLifetimeLogger> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var version = configuration["ServiceVersion"] is { Length: > 0 } value ? value : "unknown";
        lifetime.ApplicationStarted.Register(() => logger.LogInformation("Service started. Version={ServiceVersion}", version));
        lifetime.ApplicationStopping.Register(() => logger.LogInformation("Service stopping. Version={ServiceVersion}", version));
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
