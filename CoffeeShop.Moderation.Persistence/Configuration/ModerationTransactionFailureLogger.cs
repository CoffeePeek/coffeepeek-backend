using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging;

namespace CoffeeShop.Moderation.Persistence.Configuration;

internal sealed class ModerationTransactionFailureLogger : DbTransactionInterceptor
{
    public override void TransactionFailed(DbTransaction transaction, TransactionErrorEventData eventData)
        => LogFailure(eventData, CancellationToken.None);

    public override Task TransactionFailedAsync(DbTransaction transaction, TransactionErrorEventData eventData,
        CancellationToken cancellationToken = default)
    {
        LogFailure(eventData, cancellationToken);
        return Task.CompletedTask;
    }

    private static void LogFailure(TransactionErrorEventData eventData, CancellationToken cancellationToken)
    {
        if (eventData.Context is not { } db)
            return;

        var cause = eventData.Exception.GetBaseException();
        if (cause is OperationCanceledException cancelled &&
            (cancellationToken.IsCancellationRequested || cancelled.CancellationToken.IsCancellationRequested))
            return;

        // Database exception text can include SQL values and connection credentials.
        db.GetService<ILoggerFactory>().CreateLogger<ModerationTransactionFailureLogger>().LogError(
            "Moderation transaction {Action} failed after {ElapsedMs:0.0} ms: {FailureType}, SQLSTATE {SqlState}",
            eventData.Action, eventData.Duration.TotalMilliseconds, cause.GetType().Name,
            (cause as DbException)?.SqlState);
    }
}
