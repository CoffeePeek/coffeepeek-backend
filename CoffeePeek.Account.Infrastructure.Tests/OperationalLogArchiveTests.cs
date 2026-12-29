using System.Text.Json;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Attribution;
using CoffeePeek.Shared.Web.Logging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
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
    public void ServiceLogger_KeepsApplicationEventsAndFrameworkFailures()
    {
        var path = NewTemporaryDirectory();
        try
        {
            var builder = Host.CreateApplicationBuilder();
            builder.Configuration["OperationalLogs:Path"] = path;
            builder.AddSerilogLogging("gateway");
            using (var host = builder.Build())
            {
                var loggers = host.Services.GetRequiredService<ILoggerFactory>();
                var listener = loggers.CreateLogger("Wolverine.RabbitMQ.Internal.RabbitMqListener");
                listener.LogInformation("Declared a queue");
                listener.LogWarning("Lost connection to broker");
                loggers.CreateLogger("Yarp.ReverseProxy.Forwarder.HttpForwarder")
                    .LogInformation(new EventId(9, "Proxying"), "Forwarding a request");
                var polly = loggers.CreateLogger("Polly");
                polly.LogInformation(new EventId(3), "Successful first attempt");
                polly.LogError(new EventId(3), "Failed resilience attempt");
                loggers.CreateLogger("CoffeePeek.Gateway").LogInformation("Business event");
            }

            var file = Assert.Single(Directory.EnumerateFiles(path, "gateway-*.jsonl"));
            var lines = File.ReadAllLines(file);
            Assert.Collection(lines,
                line => Assert.Contains("Lost connection to broker", line),
                line => Assert.Contains("Failed resilience attempt", line),
                line => Assert.Contains("Business event", line));
        }
        finally
        {
            Directory.Delete(path, true);
        }
    }

    [Fact]
    public void ServiceLogger_OmitsRoutineSignInAndBrokerEventsButKeepsUntrustedIdentity()
    {
        var path = NewTemporaryDirectory();
        try
        {
            var builder = Host.CreateApplicationBuilder();
            builder.Configuration["OperationalLogs:Path"] = path;
            builder.AddSerilogLogging("account");
            using (var host = builder.Build())
            {
                var loggers = host.Services.GetRequiredService<ILoggerFactory>();
                var authentication = loggers.CreateLogger("CoffeePeek.Shared.Auth.HeaderAuthenticationHandler");
                authentication.LogInformation(new EventId(12), "anonymous-request");
                authentication.LogInformation(new EventId(7), "untrusted-identity");
                var sender = loggers.CreateLogger("Wolverine.RabbitMQ.Internal.RabbitMqSender");
                sender.LogInformation("Declared Rabbit Mq exchange");
                sender.LogError("broker-failure");
            }

            Assert.Collection(File.ReadAllLines(Assert.Single(Directory.EnumerateFiles(path, "account-*.jsonl"))),
                line => Assert.Contains("untrusted-identity", line),
                line => Assert.Contains("broker-failure", line));
        }
        finally { Directory.Delete(path, true); }
    }

    [Fact]
    public void MediaLogger_OmitsOnlyHealthFailuresThatStorageMonitorsReport()
    {
        var path = NewTemporaryDirectory();
        try
        {
            var builder = Host.CreateApplicationBuilder();
            builder.Configuration["OperationalLogs:Path"] = path;
            builder.AddSerilogLogging("media");
            using (var host = builder.Build())
            {
                var health = host.Services.GetRequiredService<ILoggerFactory>()
                    .CreateLogger("Microsoft.Extensions.Diagnostics.HealthChecks.DefaultHealthCheckService");
                foreach (var name in new[] { "checkin-private-storage", "checkin-private-variants", "postgres" })
                    health.LogError(new EventId(103), "Health check {HealthCheckName} is unhealthy", name);
            }

            Assert.Contains("postgres",
                Assert.Single(File.ReadAllLines(Assert.Single(Directory.EnumerateFiles(path, "media-*.jsonl")))));
        }
        finally { Directory.Delete(path, true); }
    }

    [Theory]
    [InlineData("mobile-7f3a:1", "mobile-7f3a:1")]
    [InlineData("person@example.test", "server-trace")]
    [InlineData("two words", "server-trace")]
    [InlineData(null, "server-trace")]
    public async Task WebLogger_RecordsReleaseVersionAndRequestCorrelation(string? header, string expected)
    {
        var path = NewTemporaryDirectory();
        try
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.Configuration["OperationalLogs:Path"] = path;
            builder.Configuration["ServiceVersion"] = "sha-test";
            builder.Configuration["urls"] = "http://127.0.0.1:0";
            builder.AddSerilogLogging("shops");
            var ct = TestContext.Current.CancellationToken;
            await using (var app = builder.Build())
            {
                await app.StartAsync(ct);
                var requests = app.Services.GetRequiredService<IHttpContextAccessor>();
                var context = new DefaultHttpContext { TraceIdentifier = "server-trace" };
                if (header is not null) context.Request.Headers[CorrelationId.HeaderName] = header;
                requests.HttpContext = context;
                app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("CoffeePeek.Test").LogWarning("in-request");
                requests.HttpContext = null;
                await app.StopAsync(ct);
            }

            var entries = File.ReadAllLines(Assert.Single(Directory.EnumerateFiles(path, "shops-*.jsonl")))
                .Select(line => JsonDocument.Parse(line).RootElement).ToArray();
            string? Message(JsonElement entry) => entry.GetProperty("message").GetString();
            Assert.Contains(entries, e => Message(e) == "Service started. Version=\"sha-test\"");
            Assert.Contains(entries, e => Message(e) == "Service stopping. Version=\"sha-test\"");
            var request = Assert.Single(entries, e => Message(e) == "in-request");
            Assert.Equal(expected, request.GetProperty("correlationId").GetString());
        }
        finally { Directory.Delete(path, true); }
    }

    [Fact]
    public void ServiceLogger_OmitsOnlyKnownOptionalContactModelWarnings()
    {
        var path = NewTemporaryDirectory();
        try
        {
            var builder = Host.CreateApplicationBuilder();
            builder.Configuration["OperationalLogs:Path"] = path;
            builder.AddSerilogLogging("moderation");
            using (var host = builder.Build())
            {
                var model = host.Services.GetRequiredService<ILoggerFactory>()
                    .CreateLogger("Microsoft.EntityFrameworkCore.Model.Validation");
                model.LogWarning(new EventId(20606), "Optional dependent {entityType}", "ModerationShopContact");
                model.LogWarning(new EventId(20606), "Optional dependent {entityType}", "ModerationRoasterContact");
                model.LogWarning(new EventId(20606), "Optional dependent {entityType}", "NewOptionalEntity");
                model.LogWarning(new EventId(20607), "Unexpected save warning for {entityType}", "ModerationShopContact");
            }

            var file = Assert.Single(Directory.EnumerateFiles(path, "moderation-*.jsonl"));
            Assert.Collection(File.ReadAllLines(file),
                line => Assert.Contains("NewOptionalEntity", line),
                line => Assert.Contains("Unexpected save warning", line));
        }
        finally
        {
            Directory.Delete(path, true);
        }
    }

    [Fact]
    public void AccountLogger_OmitsExpectedAuthDenialsButKeepsUnexpectedFailures()
    {
        var path = NewTemporaryDirectory();
        try
        {
            var builder = Host.CreateApplicationBuilder();
            builder.Configuration["OperationalLogs:Path"] = path;
            builder.AddSerilogLogging("account");
            using (var host = builder.Build())
            {
                var loggers = host.Services.GetRequiredService<ILoggerFactory>();
                var login = loggers.CreateLogger("CoffeePeek.Account.Application.Features.Auth.Login.LoginUserCommand");
                var refresh = loggers.CreateLogger("CoffeePeek.Account.Application.Features.Auth.RefreshToken.RefreshTokenCommand");
                const string invocation = "Invocation of {Message} failed!";
                login.LogError(new UnauthorizedException("Email is not confirmed"), invocation, "login");
                login.LogError(new UnauthorizedException("Invalid credentials"), invocation, "password");
                refresh.LogError(new UnauthorizedException("Invalid refresh token"), invocation, "refresh");
                refresh.LogError(new InvalidOperationException("storage offline"), invocation, "refresh");
                refresh.LogError(new UnauthorizedException("unexpected token error"), invocation, "refresh");
                refresh.LogWarning("Token reuse detected");
            }

            var file = Assert.Single(Directory.EnumerateFiles(path, "account-*.jsonl"));
            Assert.Collection(File.ReadAllLines(file),
                line => Assert.Contains("storage offline", line),
                line => Assert.Contains("unexpected token error", line),
                line => Assert.Contains("Token reuse detected", line));
        }
        finally
        {
            Directory.Delete(path, true);
        }
    }

    [Fact]
    public async Task WebLogger_SkipsOnlyAbortedHttpInvocations()
    {
        var path = NewTemporaryDirectory();
        try
        {
            var builder = WebApplication.CreateBuilder();
            builder.Configuration["OperationalLogs:Path"] = path;
            builder.AddSerilogLogging("shops");
            await using (var app = builder.Build())
            {
                var logger = app.Services.GetRequiredService<ILoggerFactory>()
                    .CreateLogger("CoffeePeek.Shops.Application.Features.Feed.GetCheckInFeedQuery");
                var requests = app.Services.GetRequiredService<IHttpContextAccessor>();
                try
                {
                    requests.HttpContext = new DefaultHttpContext { RequestAborted = new CancellationToken(true) };
                    logger.LogError(new TaskCanceledException(), "Invocation of {Message} failed!", "client-disconnected");
                    logger.LogError(new InvalidOperationException(), "Invocation of {Message} failed!", "real-failure");
                    requests.HttpContext = new DefaultHttpContext();
                    logger.LogError(new TaskCanceledException(), "Invocation of {Message} failed!", "internal-cancellation");
                    requests.HttpContext = null;
                    logger.LogError(new TaskCanceledException(), "Invocation of {Message} failed!", "background-cancellation");
                }
                finally
                {
                    requests.HttpContext = null;
                }
            }

            var file = Assert.Single(Directory.EnumerateFiles(path, "shops-*.jsonl"));
            var log = await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken);
            Assert.DoesNotContain("client-disconnected", log);
            Assert.Contains("real-failure", log);
            Assert.Contains("internal-cancellation", log);
            Assert.Contains("background-cancellation", log);
        }
        finally
        {
            Directory.Delete(path, true);
        }
    }

    [Theory]
    [InlineData("account", "CoffeePeek.Account.Application.Features.Auth.RegisterUser.RegisterUserCommand", "Username already exists", "domain")]
    [InlineData("account", "CoffeePeek.Account.Application.Features.Auth.Email.ConfirmEmail.ConfirmEmailCommand", "Token expired.", "domain")]
    [InlineData("account", "CoffeePeek.Account.Application.Features.Auth.Email.ConfirmEmail.ConfirmEmailCommand", "Invalid token.", "domain")]
    [InlineData("account", "CoffeePeek.Account.Application.Features.Auth.RegisterUser.RegisterUserCommand", "Username can only contain letters, numbers, dots, and underscores, and must start with a letter.", "domain")]
    [InlineData("account", "CoffeePeek.Account.Application.Features.Auth.Email.ConfirmEmail.ConfirmEmailCommand", "User not found.", "not-found")]
    [InlineData("account", "CoffeePeek.Account.Application.Features.Auth.OAuthLogin.GoogleLoginCommand", "An account with this email already exists. Please log in with your email and password and link the external provider from your profile settings.", "unauthorized")]
    [InlineData("account", "CoffeePeek.Account.Application.Features.Auth.AppleLogin.AppleLoginCommand", "An account with this email already exists. Please log in with your email and password and link the external provider from your profile settings.", "unauthorized")]
    [InlineData("shops", "CoffeePeek.Shops.Application.Features.CheckIn.CreateUnifiedCheckInCommand", "Check-ins at the same coffee shop can be created once every 3 hours.", "validation")]
    [InlineData("shops", "CoffeePeek.Shops.Application.Features.Feed.GetCheckInFeedQuery", "Feed author not found.", "not-found")]
    [InlineData("shops", "CoffeePeek.Shops.Application.Features.Feed.GetCheckInFeedQuery", "Feed filter not found.", "not-found")]
    [InlineData("shops", "CoffeePeek.Shops.Application.Features.Loyalty.GetPublicLoyaltyProgramQuery", "Loyalty resource not found.", "not-found")]
    [InlineData("shops", "CoffeePeek.Shops.Application.Features.Loyalty.ScanLoyaltyQrQuery", "Loyalty resource not found.", "not-found")]
    [InlineData("shops", "CoffeePeek.Shops.Application.Features.Attribution.CreateShareAttributionCommand", "Invalid attribution request.", "attribution")]
    [InlineData("shops", "CoffeePeek.Shops.Application.Features.Attribution.TouchAttributionCommand", "Invalid app version.", "attribution")]
    public void ServiceLogger_OmitsKnownInputDenialsButKeepsInfrastructureAndConsumerFailures(
        string service, string category, string message, string type)
    {
        var path = NewTemporaryDirectory();
        try
        {
            var builder = Host.CreateApplicationBuilder();
            builder.Configuration["OperationalLogs:Path"] = path;
            builder.AddSerilogLogging(service);
            using (var host = builder.Build())
            {
                var factory = host.Services.GetRequiredService<ILoggerFactory>();
                var logger = factory.CreateLogger(category);
                BaseException denial = type switch
                {
                    "attribution" => new AttributionException(message),
                    "not-found" => new NotFoundException(message),
                    "unauthorized" => new UnauthorizedException(message),
                    "validation" => new ValidationException(message),
                    _ => new DomainException(message)
                };
                const string invocation = "Invocation of {Message} failed!";
                logger.LogError(denial, invocation, "expected-rejection");
                logger.LogError(new DomainException("Default role not found"), invocation, "missing-role");
                logger.LogError(new DomainException(message, new IOException()), invocation, "wrapped-failure");
                logger.LogError(new DomainException(message, statusCode: 503), invocation, "server-failure");
                factory.CreateLogger("CoffeePeek.Contract.Events.Moderation.ModerationShopApprovedEvent")
                    .LogError(new DomainException(message), "Failed to process message {Message}", "background-failure");
            }
            var file = Assert.Single(Directory.EnumerateFiles(path, service + "-*.jsonl"));
            var log = File.ReadAllText(file);
            Assert.DoesNotContain("expected-rejection", log);
            Assert.Contains("missing-role", log);
            Assert.Contains("wrapped-failure", log);
            Assert.Contains("server-failure", log);
            Assert.Contains("background-failure", log);
        }
        finally { Directory.Delete(path, true); }
    }

    [Theory]
    [InlineData("account", "CoffeePeek.Account.Application.Features.User.SelectUsername.SelectUsernameCommand")]
    [InlineData("account", "CoffeePeek.Account.Application.Features.User.UpdateUserProfile.UpdateUsername.UpdateProfileUsernameCommand")]
    [InlineData("shops", "CoffeePeek.Shops.Application.Features.Attribution.TouchAttributionCommand")]
    public void ServiceLogger_OmitsOnlyPreciseExpectedUsernameAndExpiredObserverDenials(string service, string category)
    {
        var path = NewTemporaryDirectory();
        try
        {
            var builder = Host.CreateApplicationBuilder();
            builder.Configuration["OperationalLogs:Path"] = path;
            builder.AddSerilogLogging(service);
            using (var host = builder.Build())
            {
                var factory = host.Services.GetRequiredService<ILoggerFactory>();
                var logger = factory.CreateLogger(category);
                var observer = service == "shops";
                BaseException Denial(string code, int status) => observer
                    ? new AttributionException("Observer lease expired.", status, code)
                    : new ConflictException("Username already exists.", code, status);
                var expectedCode = observer ? "OBSERVER_EXPIRED" : "USERNAME_TAKEN";
                var expectedStatus = observer ? 401 : 409;
                const string invocation = "Invocation of {Message} failed!";
                logger.LogError(Denial(expectedCode, expectedStatus), invocation, "expected-rejection");
                if (observer)
                {
                    logger.LogError(Denial("OBSERVER_REVOKED", 410), invocation, "expected-revoked");
                    logger.LogError(Denial("OBSERVER_REVOKED", 401), invocation, "revoked-wrong-status");
                }
                else
                    logger.LogError(new ConflictException("Username already exists.", expectedCode), invocation, "expected-with-implicit-status");
                logger.LogError(Denial("OTHER_CODE", expectedStatus), invocation, "wrong-code");
                logger.LogError(Denial(expectedCode, observer ? 400 : 503), invocation, "wrong-status");
                logger.LogError(new DomainException("unrelated denial", expectedCode, expectedStatus), invocation, "wrong-type");
                logger.LogError(new ConflictException("wrapped failure", new IOException(), expectedCode, expectedStatus), invocation, "wrapped-failure");
                logger.LogError(Denial(expectedCode, expectedStatus), "Background failure: {Message}", "wrong-template");
                factory.CreateLogger("CoffeePeek.Contract.Events.UnrelatedConsumer")
                    .LogError(Denial(expectedCode, expectedStatus), invocation, "wrong-category");
                logger.LogWarning(Denial(expectedCode, expectedStatus), "Request denied: {Message}", "bounded-warning");
            }
            var log = File.ReadAllText(Assert.Single(Directory.EnumerateFiles(path, service + "-*.jsonl")));
            Assert.DoesNotContain("expected-rejection", log);
            Assert.DoesNotContain("expected-with-implicit-status", log);
            Assert.DoesNotContain("expected-revoked", log);
            if (service == "shops") Assert.Contains("revoked-wrong-status", log);
            foreach (var retained in new[] { "wrong-code", "wrong-status", "wrong-type", "wrapped-failure", "wrong-template", "wrong-category", "bounded-warning" })
                Assert.Contains(retained, log);
        }
        finally { Directory.Delete(path, true); }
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
