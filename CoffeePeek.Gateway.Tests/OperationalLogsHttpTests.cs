using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using CoffeePeek.Gateway.OperationalLogging;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Web.Logging;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoffeePeek.Gateway.Tests;

public sealed class OperationalLogsHttpTests
{
    private static readonly Guid AdminId = Guid.Parse("fd3875d5-ff43-47c0-96cb-48c16fe22adf");

    [Fact]
    public async Task OnlyAdminCanReadOrExportLogs()
    {
        await using var fixture = await Fixture.StartAsync();
        foreach (var path in new[] { "/api/admin/logs", "/api/admin/logs/export" })
        {
            using var anonymous = await fixture.Client.GetAsync(path, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Add("X-Test-Role", RoleConsts.Moderator);
            using var moderator = await fixture.Client.SendAsync(request, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.Forbidden, moderator.StatusCode);
            using var admin = await fixture.AdminGetAsync(path);
            Assert.Equal(HttpStatusCode.OK, admin.StatusCode);
        }
    }

    [Fact]
    public async Task SearchFiltersSortsAndPagesWithinSevenDays()
    {
        await using var fixture = await Fixture.StartAsync();
        var now = DateTimeOffset.UtcNow;
        await fixture.WriteAsync("gateway", [
            Entry("gateway", "Error", "first timeout", now.AddHours(-2)),
            Entry("gateway", "Error", "second timeout", now.AddHours(-1)),
            Entry("gateway", "Information", "request finished", now.AddMinutes(-5)),
            Entry("gateway", "Error", "old timeout", now.AddDays(-8))
        ]);
        await fixture.WriteAsync("shops", [Entry("shops", "Error", "shops timeout", now)]);

        using var response = await fixture.AdminGetAsync(
            "/api/admin/logs?service=gateway&level=Error&q=timeout&sort=asc&page=2&pageSize=1");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var root = body.RootElement;
        Assert.Equal(2, root.GetProperty("total").GetInt32());
        Assert.Equal(2, root.GetProperty("totalPages").GetInt32());
        Assert.Equal(2, root.GetProperty("page").GetInt32());
        Assert.Equal("second timeout", root.GetProperty("items")[0].GetProperty("message").GetString());
        Assert.Equal("gateway", root.GetProperty("items")[0].GetProperty("service").GetString());
    }

    [Fact]
    public async Task ResolvingErrorsUpdatesFiltersAndExportsAndCanBeUndone()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync();
        var now = DateTimeOffset.UtcNow;
        var error = Entry("gateway", "Error", "timeout", now);
        var warning = Entry("gateway", "Warning", "retrying", now);
        await fixture.WriteAsync("gateway", [error, error, warning]);
        await fixture.WriteAsync("account", [Entry("account", "Fatal", "timeout", now)]);
        var open = await fixture.GetPageAsync("?resolution=open");
        Assert.Equal(3, open.Total);
        Assert.Equal(3, open.Items.Select(entry => entry.Id).Distinct().Count());
        Assert.All(open.Items, entry => Assert.Null(entry.Resolution));
        var ids = open.Items.Select(entry => Assert.IsType<string>(entry.Id)).ToArray();

        // A valid-looking but missing ID must leave the whole batch open.
        var missing = ids[0][..^1] + (ids[0][^1] == '0' ? '1' : '0');
        using var notFound = await fixture.SetResolutionAsync([ids[0], missing], resolved: true);
        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);
        Assert.Equal(3, (await fixture.GetPageAsync("?resolution=open")).Total);

        using var resolved = await fixture.SetResolutionAsync(ids, resolved: true);
        Assert.Equal(HttpStatusCode.NoContent, resolved.StatusCode);
        Assert.Equal("no-store", resolved.Headers.CacheControl?.ToString());
        Assert.Empty((await fixture.GetPageAsync("?resolution=open")).Items);
        var closed = await fixture.GetPageAsync("?resolution=resolved&pageSize=1");
        Assert.Equal(3, closed.Total);
        Assert.Equal(3, closed.TotalPages);
        var resolution = Assert.IsType<LogResolution>(Assert.Single(closed.Items).Resolution);
        Assert.Equal(AdminId, resolution.ResolvedBy);
        Assert.InRange(resolution.ResolvedAtUtc, now, DateTimeOffset.UtcNow);

        using var reopenedStore = new LogResolutionStore(new OperationalLogArchive(fixture.DirectoryPath), TimeProvider.System);
        Assert.Equal(3, (await reopenedStore.ReadAsync(ct)).Count);
        using var repeated = await fixture.SetResolutionAsync(ids, resolved: true);
        Assert.Equal(HttpStatusCode.NoContent, repeated.StatusCode);
        Assert.Equal(resolution, Assert.Single((await fixture.GetPageAsync("?resolution=resolved&pageSize=1")).Items).Resolution);

        using var export = await fixture.AdminGetAsync("/api/admin/logs/export?resolution=resolved");
        var csv = await export.Content.ReadAsStringAsync(ct);
        Assert.Contains("id,resolvedAtUtc,resolvedBy", csv);
        Assert.Contains(AdminId.ToString(), csv);
        Assert.DoesNotContain("retrying", csv);

        // Even an identical log line appended later is a new occurrence.
        await fixture.WriteAsync("gateway", [error, error, warning, error]);
        var recurrence = Assert.Single((await fixture.GetPageAsync("?resolution=open")).Items);
        Assert.DoesNotContain(recurrence.Id, ids);

        using var reopened = await fixture.SetResolutionAsync([ids[0]], resolved: false);
        Assert.Equal(HttpStatusCode.NoContent, reopened.StatusCode);
        Assert.Contains((await fixture.GetPageAsync("?resolution=open")).Items, entry => entry.Id == ids[0]);
        Assert.Equal(2, (await fixture.GetPageAsync("?resolution=resolved")).Total);
        Assert.Equal(5, (await fixture.GetPageAsync("")).Total);
    }

    [Fact]
    public async Task ResolutionRequiresAdminIdentityAndValidRequest()
    {
        await using var fixture = await Fixture.StartAsync();
        await fixture.WriteAsync("gateway", [Entry("gateway", "Error", "timeout", DateTimeOffset.UtcNow)]);
        var id = Assert.IsType<string>(Assert.Single((await fixture.GetPageAsync("")).Items).Id);
        using var anonymous = await fixture.SetResolutionAsync([id], true, role: null);
        using var moderator = await fixture.SetResolutionAsync([id], true, RoleConsts.Moderator);
        using var invalidId = await fixture.SetResolutionAsync(["../invalid"], true);
        using var missingState = await fixture.SetResolutionAsync([id], null);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, moderator.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalidId.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missingState.StatusCode);
        Assert.Empty((await fixture.GetPageAsync("?resolution=resolved")).Items);
    }

    [Fact]
    public async Task ListAndExportExcludeRoutineEntriesAlreadyInTheArchive()
    {
        await using var fixture = await Fixture.StartAsync();
        var now = DateTimeOffset.UtcNow;
        const string forwarder = "Yarp.ReverseProxy.Forwarder.HttpForwarder";
        await fixture.WriteAsync("gateway", [
            Entry("gateway", "Information", "Declared a queue", now) with
            {
                Category = "Wolverine.Runtime.WolverineRuntime", EventId = null
            },
            Entry("gateway", "Information", "Forwarding a request", now) with { Category = forwarder, EventId = 9 },
            Entry("gateway", "Error", "Forwarding failed", now) with { Category = forwarder },
            Entry("gateway", "Information", "Business event", now)
        ]);

        using var list = await fixture.AdminGetAsync("/api/admin/logs");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        using var body = JsonDocument.Parse(await list.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(2, body.RootElement.GetProperty("total").GetInt32());

        using var export = await fixture.AdminGetAsync("/api/admin/logs/export?format=csv");
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        var csv = await export.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain("Declared a queue", csv);
        Assert.DoesNotContain("Forwarding a request", csv);
        Assert.Contains("Forwarding failed", csv);
        Assert.Contains("Business event", csv);
    }

    [Fact]
    public async Task ExportIncludesReadableFieldsAndProtectsCsvCells()
    {
        await using var fixture = await Fixture.StartAsync();
        await fixture.WriteAsync("gateway", [Entry("gateway", "Error", "=HYPERLINK(\"x\")",
            DateTimeOffset.UtcNow, "System.Exception: failed\n at Service.Run()")]);

        using var csv = await fixture.AdminGetAsync("/api/admin/logs/export?format=csv");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        Assert.Equal("text/csv", csv.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", csv.Content.Headers.ContentDisposition?.DispositionType);
        var csvText = await csv.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("timestampUtc,service,level,category,eventId,message,exception,correlationId,traceId", csvText);
        Assert.Contains("'=HYPERLINK", csvText);
        Assert.Contains("System.Exception: failed", csvText);

        using var jsonl = await fixture.AdminGetAsync("/api/admin/logs/export?format=jsonl");
        Assert.Equal(HttpStatusCode.OK, jsonl.StatusCode);
        var line = (await jsonl.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Trim();
        using var record = JsonDocument.Parse(line);
        Assert.Equal("Error", record.RootElement.GetProperty("level").GetString());
        Assert.Equal("gateway", record.RootElement.GetProperty("service").GetString());
    }

    [Theory]
    [InlineData("service=../../secret")]
    [InlineData("level=Verbose")]
    [InlineData("page=0")]
    [InlineData("pageSize=201")]
    [InlineData("sort=random")]
    [InlineData("from=2026-11-12T12:00:00Z&to=2026-11-11T12:00:00Z")]
    [InlineData("service=gateway&service=shops")]
    [InlineData("resolution=other")]
    public async Task InvalidFiltersReturnBadRequest(string query)
    {
        await using var fixture = await Fixture.StartAsync();
        using var response = await fixture.AdminGetAsync("/api/admin/logs?" + query);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ExportRequiresNarrowerFiltersAboveTenThousandRecords()
    {
        await using var fixture = await Fixture.StartAsync();
        var entry = Entry("gateway", "Information", "many", DateTimeOffset.UtcNow);
        await fixture.WriteAsync("gateway", Enumerable.Repeat(entry, 10_001));
        using var response = await fixture.AdminGetAsync("/api/admin/logs/export");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task CorruptAndNullFieldLinesDoNotBreakTheLogViewer()
    {
        await using var fixture = await Fixture.StartAsync();
        await fixture.WriteRawAsync("gateway", [
            "not json",
            $$"""{"timestampUtc":"{{DateTimeOffset.UtcNow:O}}","service":null,"level":"Error","category":"test","message":"bad"}""",
            JsonSerializer.Serialize(Entry("gateway", "Error", "valid", DateTimeOffset.UtcNow),
                new JsonSerializerOptions(JsonSerializerDefaults.Web))
        ]);
        using var response = await fixture.AdminGetAsync("/api/admin/logs");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(1, body.RootElement.GetProperty("total").GetInt32());
        Assert.Equal("valid", body.RootElement.GetProperty("items")[0].GetProperty("message").GetString());
    }

    private static LogEntry Entry(string service, string level, string message, DateTimeOffset at,
        string? exception = null) => new()
    {
        TimestampUtc = at, Service = service, Level = level, Category = "CoffeePeek.Tests",
        EventId = 42, Message = message, Exception = exception, CorrelationId = "correlation-test"
    };

    private sealed class Fixture(WebApplication app, string directory) : IAsyncDisposable
    {
        public HttpClient Client { get; } = new() { BaseAddress = new Uri(app.Urls.Single()) };
        public string DirectoryPath => directory;

        public static async Task<Fixture> StartAsync()
        {
            var directory = Path.Combine(Path.GetTempPath(), "CoffeePeekOperationalLogTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Logging.ClearProviders();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["OperationalLogs:Path"] = directory
            });
            builder.Services.AddAuthentication("Test")
                .AddScheme<AuthenticationSchemeOptions, HeaderRoleAuthenticationHandler>("Test", _ => { });
            builder.Services.AddAuthorizationBuilder()
                .AddPolicy(RoleConsts.Admin, policy => policy.RequireRole(RoleConsts.Admin));
            builder.Services.AddAdminLogs(builder.Configuration);
            var app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapAdminLogs();
            await app.StartAsync();
            return new Fixture(app, directory);
        }

        public async Task WriteAsync(string service, IEnumerable<LogEntry> entries)
        {
            await WriteRawAsync(service, entries.Select(entry =>
                JsonSerializer.Serialize(entry, new JsonSerializerOptions(JsonSerializerDefaults.Web))));
        }

        public Task WriteRawAsync(string service, IEnumerable<string> lines) =>
            File.WriteAllLinesAsync(Path.Combine(directory, $"{service}-{DateTimeOffset.UtcNow:yyyyMMdd}.jsonl"), lines);

        public async Task<HttpResponseMessage> AdminGetAsync(string path)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Add("X-Test-Role", RoleConsts.Admin);
            return await Client.SendAsync(request, TestContext.Current.CancellationToken);
        }

        public async Task<LogPage> GetPageAsync(string query)
        {
            using var response = await AdminGetAsync("/api/admin/logs" + query);
            response.EnsureSuccessStatusCode();
            return Assert.IsType<LogPage>(await response.Content.ReadFromJsonAsync<LogPage>(
                TestContext.Current.CancellationToken));
        }

        public async Task<HttpResponseMessage> SetResolutionAsync(string[] ids, bool? resolved,
            string? role = RoleConsts.Admin)
        {
            using var request = new HttpRequestMessage(HttpMethod.Put, "/api/admin/logs/resolution")
            {
                Content = JsonContent.Create(new LogResolutionRequest(ids, resolved))
            };
            if (role is not null)
                request.Headers.Add("X-Test-Role", role);
            return await Client.SendAsync(request, TestContext.Current.CancellationToken);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await app.StopAsync();
            await app.DisposeAsync();
            Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class HeaderRoleAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var role = Request.Headers["X-Test-Role"].ToString();
            if (string.IsNullOrEmpty(role)) return Task.FromResult(AuthenticateResult.NoResult());
            var principal = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.Role, role), new Claim(ClaimTypes.NameIdentifier, AdminId.ToString())],
                Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}
