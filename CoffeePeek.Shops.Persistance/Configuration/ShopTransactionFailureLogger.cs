using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging;

namespace CoffeePeek.Shops.Persistance.Configuration;

internal sealed class ShopTransactionFailureLogger : DbTransactionInterceptor
{
    public override void TransactionFailed(DbTransaction transaction, TransactionErrorEventData eventData)
        => LogFailure(eventData, CancellationToken.None);

    private static void LogFailure(TransactionErrorEventData eventData, CancellationToken cancellationToken)
    {
        if (eventData.Context is not { } db)
            return;

        var cause = eventData.Exception.GetBaseException();
        if (cause is OperationCanceledException cancelled &&
            (cancellationToken.IsCancellationRequested || cancelled.CancellationToken.IsCancellationRequested))
            return;

        db.GetService<ILoggerFactory>().CreateLogger<ShopTransactionFailureLogger>().LogError(
            "Shops transaction {Action} failed after {ElapsedMs:0.0} ms: {FailureType}, SQLSTATE {SqlState}",
            eventData.Action, eventData.Duration.TotalMilliseconds, cause.GetType().Name,
            (cause as DbException)?.SqlState);
    }

    public override Task TransactionFailedAsync(DbTransaction transaction, TransactionErrorEventData eventData,
        CancellationToken cancellationToken = default)
    {
        LogFailure(eventData, cancellationToken);
        return Task.CompletedTask;
    }
}
