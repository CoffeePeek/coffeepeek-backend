using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoffeePeek.Account.Infrastructure.Identity;

public sealed class GoogleSigningKeysRefreshService(GoogleSigningKeys keys, IOptions<OAuthGoogleOptions> options,
    ILogger<GoogleSigningKeysRefreshService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.IsNullOrWhiteSpace(options.Value.ClientId)) return;
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try { await keys.RefreshIfNeededAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) when (ex is HttpRequestException or TimeoutException)
            {
                logger.LogWarning("Google signing-key refresh failed ({FailureType}); it will be retried", ex.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
