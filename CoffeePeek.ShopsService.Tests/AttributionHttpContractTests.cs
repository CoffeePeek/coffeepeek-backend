using System.Net;
using System.Text;
using CoffeePeek.Contract.Dtos.Attribution;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shops.Application.Features.Attribution;
using CoffeePeek.ShopsService;
using CoffeePeek.ShopsService.Controllers;
using Moq;
namespace CoffeePeek.ShopsService.Tests;

public sealed class AttributionHttpContractTests
{
    [Fact]
    public async Task HttpBoundaryEnforcesPermissionsStrictBodiesHeadersAndNoStore()
    {
        var ct = TestContext.Current.CancellationToken;
        const string gatewaySecret = "test-attribution-gateway-secret-at-least-32-chars";
        var store = new Mock<IAttributionStore>(MockBehavior.Strict);
        store.Setup(x => x.ResolveAsync("abcdefghijklmnop", It.IsAny<CancellationToken>())).ReturnsAsync(new AttributionResolveDto(new("home"), "/", true));
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["GatewayAuth:SecretKey"] = gatewaySecret });
        builder.Services.AddPresentation(builder.Configuration);
        builder.Services.AddControllers().AddApplicationPart(typeof(AttributionController).Assembly);
        builder.Services.Configure<AttributionOptions>(o => o.AnalyticsEnabled = false);
        builder.Services.AddSingleton(store.Object);
        builder.Services.AddSingleton(new Mock<Wolverine.IMessageBus>(MockBehavior.Strict).Object);
        var logs = new RejectionLog();
        builder.Logging.ClearProviders().AddProvider(logs);
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync(ct);
        try
        {
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(app.Urls.Single()) };
            using var capabilities = await client.GetAsync("/api/v1/attribution/capabilities", ct);
            Assert.Equal(HttpStatusCode.OK, capabilities.StatusCode);
            Assert.True(capabilities.Headers.CacheControl!.NoStore);
            Assert.Contains("\"analyticsEnabled\":false", await capabilities.Content.ReadAsStringAsync(ct));
            using var adminAnonymous = await client.GetAsync("/api/admin/v1/acquisition-options", ct);
            Assert.Equal(HttpStatusCode.Unauthorized, adminAnonymous.StatusCode);
            using var claimAnonymous = await client.PostAsync("/api/v1/attribution/claim", Json("{}"), ct);
            Assert.Equal(HttpStatusCode.Unauthorized, claimAnonymous.StatusCode);
            using var noKey = await client.PostAsync("/api/v1/attribution/resolve", Json("{\"contractVersion\":1,\"code\":\"abcdefghijklmnop\"}"), ct);
            Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);
            using var link = await client.GetAsync("/l/abcdefghijklmnop", ct);
            Assert.Equal(HttpStatusCode.Found, link.StatusCode);
            Assert.True(link.Headers.CacheControl!.NoStore);
            Assert.Equal("https://coffeepeek.by/?cp_link=abcdefghijklmnop", link.Headers.Location!.ToString());
            Assert.Equal("no-referrer", Assert.Single(link.Headers.GetValues("Referrer-Policy")));
            client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString());
            using var union = await client.PostAsync("/api/v1/attribution/touches", Json("{\"contractVersion\":1,\"observationId\":\"11111111-1111-1111-1111-111111111111\",\"entry\":{\"kind\":\"external\",\"landingPath\":\"/\",\"code\":null},\"context\":null}"), ct);
            Assert.Equal(HttpStatusCode.BadRequest, union.StatusCode);
            client.DefaultRequestHeaders.Add(GatewayHeaderConsts.XUserId, Guid.NewGuid().ToString());
            client.DefaultRequestHeaders.Add(GatewayHeaderConsts.XUserRole, RoleConsts.Admin);
            using var spoofed = await client.GetAsync("/api/admin/v1/acquisition-options", ct);
            Assert.Equal(HttpStatusCode.Unauthorized, spoofed.StatusCode);
            client.DefaultRequestHeaders.Add(GatewayHeaderConsts.XGatewayAuth, gatewaySecret);
            using var admin = await client.GetAsync("/api/admin/v1/acquisition-options", ct);
            Assert.Equal(HttpStatusCode.OK, admin.StatusCode);
            using var rejected = await client.PostAsync("/api/v1/share-links", Json("{\"destination\":{\"kind\":\"home\"},\"placement\":\"profile\",\"ownerUserId\":\"PII_MUST_NOT_ECHO@example.test\"}"), ct);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            Assert.DoesNotContain("PII_MUST_NOT_ECHO", await rejected.Content.ReadAsStringAsync(ct));
            using var badRevision = await client.PatchAsync("/api/admin/v1/acquisition-links/11111111-1111-1111-1111-111111111111", Json("{\"trackingEnabled\":false}"), ct);
            Assert.Equal(HttpStatusCode.BadRequest, badRevision.StatusCode);
            client.DefaultRequestHeaders.Remove(GatewayHeaderConsts.XUserRole);
            client.DefaultRequestHeaders.Add(GatewayHeaderConsts.XUserRole, RoleConsts.User);
            using var userDenied = await client.GetAsync("/api/admin/v1/acquisition-options", ct);
            Assert.Equal(HttpStatusCode.Forbidden, userDenied.StatusCode);
            store.Verify(x => x.ResolveAsync("abcdefghijklmnop", It.IsAny<CancellationToken>()), Times.Once);
            store.VerifyNoOtherCalls();
            Assert.Contains(logs.Messages, m => m.Contains("rejected with VALIDATION_FAILED and 400: A single UUID Idempotency-Key is required."));
            Assert.Contains(logs.Messages, m => m.Contains("invalid fields "));
            Assert.All(logs.Messages, m => Assert.DoesNotContain("PII_MUST_NOT_ECHO", m));
        }
        finally { await app.StopAsync(ct); }
    }
    private sealed class RejectionLog : ILoggerProvider, ILogger
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Messages { get; } = [];
        public ILogger CreateLogger(string category) => category.EndsWith("AttributionExceptionFilter") ? this : Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error, Func<TState, Exception?, string> format) => Messages.Enqueue(format(state, error));
        public void Dispose() { }
    }
    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");
}
