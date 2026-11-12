using System.Text.Json;
using CoffeePeek.Shared.Web.Logging;
using Serilog;

namespace CoffeePeek.Account.Infrastructure.Tests;

public sealed class OperationalLogArchiveTests
{
    [Fact]
    public void FileSink_WritesReadableRedactedEntry()
    {
        var path = NewTemporaryDirectory();
        try
        {
            var archive = new OperationalLogArchive(path);
            using (var logger = new LoggerConfiguration()
                .Enrich.With<SensitiveDataRedactingEnricher>()
                .WriteTo.File(new OperationalLogFormatter("gateway"), archive.GetFilePattern("gateway"),
                    rollingInterval: RollingInterval.Day)
                .CreateLogger())
            {
                logger.ForContext("SourceContext", "CoffeePeek.Gateway.Tests")
                    .ForContext("CorrelationId", "request-123")
                    .Warning("Request {Url} returned {StatusCode}",
                        "https://example.test/api?access_token=secret-value", 429);
            }

            var file = Assert.Single(Directory.EnumerateFiles(path, "gateway-*.jsonl"));
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            var entry = document.RootElement;
            Assert.Equal("gateway", entry.GetProperty("service").GetString());
            Assert.Equal("Warning", entry.GetProperty("level").GetString());
            Assert.Equal("CoffeePeek.Gateway.Tests", entry.GetProperty("category").GetString());
            Assert.Equal("request-123", entry.GetProperty("correlationId").GetString());
            Assert.Contains("[REDACTED]", entry.GetProperty("message").GetString());
            Assert.DoesNotContain("secret-value", File.ReadAllText(file));
            Assert.True(entry.GetProperty("timestampUtc").GetDateTimeOffset() <= DateTimeOffset.UtcNow);
        }
        finally
        {
            Directory.Delete(path, true);
        }
    }

    [Fact]
    public void PruneExpiredFiles_DeletesOnlyOldFilesForSelectedService()
    {
        var path = NewTemporaryDirectory();
        try
        {
            var archive = new OperationalLogArchive(path);
            var now = new DateTimeOffset(2026, 11, 12, 12, 0, 0, TimeSpan.Zero);
            var expired = Path.Combine(path, "shops-20261104.jsonl");
            var touchedButExpired = Path.Combine(path, "shops-20261103_001.jsonl");
            var current = Path.Combine(path, "shops-20261112.jsonl");
            var otherService = Path.Combine(path, "gateway-20261104.jsonl");
            var unrelated = Path.Combine(path, "shops-private-20261104.jsonl");
            foreach (var file in new[] { expired, touchedButExpired, current, otherService, unrelated })
                File.WriteAllText(file, "{}\n");
            File.SetLastWriteTimeUtc(expired, now.AddDays(-8).UtcDateTime);
            File.SetLastWriteTimeUtc(touchedButExpired, now.AddHours(-1).UtcDateTime);
            File.SetLastWriteTimeUtc(current, now.AddDays(-1).UtcDateTime);
            File.SetLastWriteTimeUtc(otherService, now.AddDays(-8).UtcDateTime);
            File.SetLastWriteTimeUtc(unrelated, now.AddDays(-8).UtcDateTime);

            Assert.Equal(2, archive.PruneExpiredFiles("shops", now));
            Assert.False(File.Exists(expired));
            Assert.False(File.Exists(touchedButExpired));
            Assert.True(File.Exists(current));
            Assert.True(File.Exists(otherService));
            Assert.True(File.Exists(unrelated));
        }
        finally
        {
            Directory.Delete(path, true);
        }
    }

    private static string NewTemporaryDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "CoffeePeek-log-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
