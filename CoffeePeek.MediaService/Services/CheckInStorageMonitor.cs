using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CoffeePeek.MediaService.Services;

/// <summary>Provision before serving traffic; audit policy outside the photo request path.</summary>
public sealed class CheckInStorageMonitor(IServiceScopeFactory scopes, CheckInStorageState state,
    TimeProvider clock, ILogger<CheckInStorageMonitor> logger) : BackgroundService, IHealthCheck
{
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var scope = scopes.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IStorageService>().EnsureCheckInBucketPrivateAsync(timeout.Token);
        await AuditAsync(timeout.Token, cancellationToken);
        state.RequireReady();
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            await AuditAsync(timeout.Token, stoppingToken);
        }
    }

    internal Task AuditAsync(CancellationToken ct) => AuditAsync(ct, ct);

    private async Task AuditAsync(CancellationToken ct, CancellationToken callerCancellation)
    {
        var observedAt = clock.GetTimestamp();
        var failure = StorageAuditFailure.PolicyUnverified;
        try
        {
            using var scope = scopes.CreateScope();
            if (await scope.ServiceProvider.GetRequiredService<IStorageService>().IsCheckInBucketPrivateAsync(ct))
            {
                state.MarkVerified(observedAt);
                return;
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            failure = StorageAuditFailure.FromException(error, callerCancellation);
        }
        if (state.RecordFailure(failure))
            logger.LogWarning("Private photo storage policy audit failed; last successful audit is still valid. Failure={FailureReason}", failure.SafeDescription);
        else
            logger.LogError("Private photo storage is not ready. Failure={FailureReason}", failure.SafeDescription);
    }

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(state.IsReady ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("Private photo storage has no recent successful policy audit. Failure=" + state.SafeFailureDescription));
}
