using CoffeePeek.Account.Application.Features.Newsletter;
using CoffeePeek.Account.Infrastructure.Newsletter;
using Microsoft.Extensions.Options;

namespace CoffeePeek.AccountService.Notifications;

public sealed class NewsletterWorker(IServiceScopeFactory scopes, IOptions<NewsletterOptions> options,
    ILogger<NewsletterWorker> log, TimeProvider time) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = 5;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var sync = scope.ServiceProvider.GetRequiredService<INewsletterSync>();
                if (await sync.ProcessOneAsync(options.Value.SegmentId!.Value, stoppingToken)) delay = 1;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                log.LogError("Newsletter sync failed ({Type}); retrying in one minute", ex.GetType().Name);
                delay = 60;
            }
            await Task.Delay(TimeSpan.FromSeconds(delay), time, stoppingToken);
        }
    }
}
