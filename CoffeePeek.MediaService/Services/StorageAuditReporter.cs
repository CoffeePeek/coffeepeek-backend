namespace CoffeePeek.MediaService.Services;

/// <summary>Reports how a storage outage starts, changes and ends instead of repeating every failed audit.</summary>
internal sealed class StorageAuditReporter(ILogger logger, string storage)
{
    // Audits run every 10 seconds: remind about a long outage every 5 minutes.
    private const int ReminderInterval = 30;
    private (bool Ready, string Failure)? reported;
    private int failures;

    public void Failed(bool ready, StorageAuditFailure failure)
    {
        failures++;
        var current = (ready, failure.SafeDescription);
        if (reported == current && failures % ReminderInterval != 0) return;
        reported = current;
        if (ready)
            logger.LogWarning("{Storage} policy audit failed; last successful audit is still valid. Failure={FailureReason}",
                storage, failure.SafeDescription);
        else
            logger.LogError("{Storage} is not ready; downloads are disabled. Failure={FailureReason} FailedAudits={FailedAudits}",
                storage, failure.SafeDescription, failures);
    }

    public void Succeeded()
    {
        if (failures == 0) return;
        logger.LogInformation("{Storage} recovered after {FailedAudits} failed audits", storage, failures);
        failures = 0;
        reported = null;
    }
}
