using System.Data.Common;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Moq;
using Npgsql;

namespace CoffeePeek.Shops.Infrastructure.Tests;

public sealed class ShopTransactionFailureLoggingTests
{
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public async Task Cancellation_IsOnlyOmittedForACancelledToken(bool exceptionCancelled, bool operationCancelled, bool expectedLog)
    {
        var logs = new ErrorLogProvider();
        using var loggerFactory = LoggerFactory.Create(builder => builder.AddProvider(logs));
        var options = new DbContextOptionsBuilder<ShopsDbContext>()
            .UseNpgsql("Host=localhost;Database=unused").UseLoggerFactory(loggerFactory);
        Persistance.DependencyInjection.ConfigureShopsDatabase(options);
        await using var db = new ShopsDbContext(options.Options);
        using var transaction = Mock.Of<DbTransaction>();
        var diagnostics = db.GetService<IDiagnosticsLogger<DbLoggerCategory.Database.Transaction>>();
        var connection = db.GetService<IRelationalConnection>();

        await diagnostics.TransactionErrorAsync(connection, transaction, Guid.NewGuid(), "Commit",
            new OperationCanceledException(new CancellationToken(exceptionCancelled)), DateTimeOffset.UtcNow,
            TimeSpan.FromMilliseconds(1), new CancellationToken(operationCancelled));

        Assert.Equal(expectedLog ? 1 : 0, logs.Errors.Count);
    }

    [Fact]
    public async Task EfTransactionErrorRecordsSqlStateWithoutDatabaseErrorText()
    {
        var logs = new ErrorLogProvider();
        using var loggerFactory = LoggerFactory.Create(builder => builder.AddProvider(logs));
        var options = new DbContextOptionsBuilder<ShopsDbContext>()
            .UseNpgsql("Host=localhost;Database=unused")
            .UseLoggerFactory(loggerFactory);
        Persistance.DependencyInjection.ConfigureShopsDatabase(options);
        await using var db = new ShopsDbContext(options.Options);
        using var transaction = Mock.Of<DbTransaction>();
        var diagnostics = db.GetService<IDiagnosticsLogger<DbLoggerCategory.Database.Transaction>>();
        var connection = db.GetService<IRelationalConnection>();
        var error = new PostgresException("private SQL values", "ERROR", "ERROR", "40001");

        await diagnostics.TransactionErrorAsync(connection, transaction, Guid.NewGuid(), "Commit",
            error, DateTimeOffset.UtcNow, TimeSpan.FromMilliseconds(12), TestContext.Current.CancellationToken);

        var record = Assert.Single(logs.Errors);
        Assert.Contains("Commit", record);
        Assert.Contains("PostgresException", record);
        Assert.Contains("40001", record);
        Assert.DoesNotContain("private SQL values", record);
    }

    private sealed class ErrorLogProvider : ILoggerProvider, ILogger
    {
        public List<string> Errors { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(level))
                Errors.Add(formatter(state, exception));
        }

        public void Dispose() { }
    }
}
