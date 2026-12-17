using System.Data;
using System.Data.Common;
using CoffeeShop.Moderation.Persistence.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace CoffeePeek.ModerationService.Tests;

public sealed class ModerationTransactionFailureLoggingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TransactionErrorRecordsActionTypeAndSqlStateWithoutSensitiveDatabaseText(bool asynchronous)
    {
        var error = new InvalidOperationException("Password=private-password; SQL value=private-value",
            new PostgresException("private SQL values", "ERROR", "ERROR", "40001"));

        var records = await ReportAsync(error, asynchronous, TestContext.Current.CancellationToken);

        var record = Assert.Single(records);
        Assert.Contains("ModerationTransactionFailureLogger", record.Category);
        Assert.Contains("Commit", record.Message);
        Assert.Contains("PostgresException", record.Message);
        Assert.Contains("40001", record.Message);
        Assert.DoesNotContain("private", record.Message);
        Assert.DoesNotContain("Host=", record.Message);
        Assert.Null(record.Exception);
    }

    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(true, false, 0)]
    [InlineData(false, true, 0)]
    public async Task CancellationIsOmittedOnlyWhenItsTokenWasActuallyCancelled(bool exceptionCancelled,
        bool operationCancelled, int expectedRecords)
    {
        var records = await ReportAsync(new OperationCanceledException(new CancellationToken(exceptionCancelled)),
            true, new CancellationToken(operationCancelled));

        Assert.Equal(expectedRecords, records.Count);
        if (expectedRecords > 0)
            Assert.Contains("OperationCanceledException", Assert.Single(records).Message);
    }

    [Fact]
    public async Task CancelledRequestDoesNotHideAnIndependentDatabaseFailure()
    {
        var records = await ReportAsync(new PostgresException("private SQL values", "ERROR", "ERROR", "40P01"),
            true, new CancellationToken(true));

        var record = Assert.Single(records);
        Assert.Contains("PostgresException", record.Message);
        Assert.Contains("40P01", record.Message);
    }

    private static async Task<List<ErrorRecord>> ReportAsync(Exception error, bool asynchronous,
        CancellationToken cancellationToken = default)
    {
        var logs = new ErrorLogProvider();
        using var loggerFactory = LoggerFactory.Create(builder => builder.AddProvider(logs));
        var options = new DbContextOptionsBuilder<ModerationDbContext>()
            .UseNpgsql("Host=localhost;Database=unused;Password=private-password").UseLoggerFactory(loggerFactory);
        CoffeeShop.Moderation.Persistence.DependencyInjection.ConfigureModerationDatabase(options);
        await using var db = new ModerationDbContext(options.Options);
        using var transaction = new UnusedTransaction();
        var diagnostics = db.GetService<IDiagnosticsLogger<DbLoggerCategory.Database.Transaction>>();
        var connection = db.GetService<IRelationalConnection>();
        if (asynchronous)
            await diagnostics.TransactionErrorAsync(connection, transaction, Guid.NewGuid(), "Commit", error,
                DateTimeOffset.UtcNow, TimeSpan.FromMilliseconds(12), cancellationToken);
        else
            diagnostics.TransactionError(connection, transaction, Guid.NewGuid(), "Commit", error,
                DateTimeOffset.UtcNow, TimeSpan.FromMilliseconds(12));
        return logs.Errors;
    }

    private sealed record ErrorRecord(string Category, string Message, Exception? Exception);

    private sealed class ErrorLogProvider : ILoggerProvider
    {
        public List<ErrorRecord> Errors { get; } = [];
        public ILogger CreateLogger(string categoryName) => new ErrorLogger(this, categoryName);
        public void Dispose() { }
        private sealed class ErrorLogger(ErrorLogProvider provider, string category) : ILogger
        {
            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (IsEnabled(level))
                    provider.Errors.Add(new(category, formatter(state, exception), exception));
            }
        }
    }

    private sealed class UnusedTransaction : DbTransaction
    {
        public override IsolationLevel IsolationLevel => IsolationLevel.Unspecified;
        protected override DbConnection? DbConnection => null;
        public override void Commit() => throw new NotSupportedException();
        public override void Rollback() => throw new NotSupportedException();
    }
}
