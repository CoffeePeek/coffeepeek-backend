using System.Text.Json;
using CoffeePeek.Contract.Enums;
using CoffeePeek.ModerationService.Telegram;
using Microsoft.Extensions.Logging;

namespace CoffeePeek.ModerationService.Tests;

public class TelegramModerationPollerTests
{
    [Theory]
    [InlineData(123L, 123L, true)]
    [InlineData(999L, 123L, false)]
    [InlineData(123L, 999L, false)]
    public void CallbackAction_RequiresConfiguredSenderAndPrivateChat(long sender, long chat, bool allowed)
    {
        var id = Guid.NewGuid();
        using var callback = JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            from = new { id = sender }, message = new { chat = new { id = chat } },
            data = $"a:{id:N}"
        }));

        Assert.Equal(allowed, TelegramModerationPoller.TryParseAction(callback.RootElement, 123,
            out var parsedId, out var decision));
        if (allowed)
        {
            Assert.Equal(id, parsedId);
            Assert.Equal(ModerationStatus.Approved, decision);
        }
    }

    [Theory]
    [InlineData(1, true, false)]
    [InlineData(2, true, false)]
    [InlineData(3, true, true)]
    [InlineData(4, true, false)]
    [InlineData(1, false, true)]
    public void PollingFailure_KeepsTheStackOnlyForPersistentOrUnexpectedErrors(int attempt, bool network, bool stack)
    {
        Exception error = network
            ? new HttpRequestException("SSL connection failed", new IOException("Connection reset by peer"))
            : new InvalidOperationException("Database is unavailable");
        var logger = new SingleEntryLogger();

        TelegramModerationPoller.LogPollingFailure(logger, error, attempt);

        Assert.Equal(LogLevel.Warning, logger.Level);
        Assert.Equal(stack ? error : null, logger.Error);
        var message = logger.Message;
        Assert.Contains($"Attempt={attempt} {error.GetType().Name}: {error.Message}", message);
        if (network) Assert.Contains("Connection reset by peer", message);
    }

    [Fact]
    public void CallbackAction_RejectsForgedPayload()
    {
        using var callback = JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            from = new { id = 123 }, message = new { chat = new { id = 123 } },
            data = $"x:{Guid.NewGuid():N}"
        }));

        Assert.False(TelegramModerationPoller.TryParseAction(callback.RootElement, 123, out _, out _));
    }

    private sealed class SingleEntryLogger : ILogger
    {
        public LogLevel? Level { get; private set; }
        public Exception? Error { get; private set; }
        public string? Message { get; private set; }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Assert.Null(Level);
            (Level, Error, Message) = (logLevel, exception, formatter(state, exception));
        }
    }
}
