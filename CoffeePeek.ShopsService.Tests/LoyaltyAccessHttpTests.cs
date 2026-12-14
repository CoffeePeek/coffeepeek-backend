using System.Net;
using System.Net.Http.Json;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.ShopsService.Controllers;
using Moq;
using Wolverine;
namespace CoffeePeek.ShopsService.Tests;
public sealed class LoyaltyAccessHttpTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    [Fact]
    public async Task AnonymousAndForgedGatewayIdentityCannotInvokeAccessCommands()
    {
        await using var fixture = await Fixture.Start(true);
        foreach (var path in new[] { "/api/loyalty/work/access", "/api/loyalty/invitations/00000000-0000-0000-0000-000000000001/accept" })
        {
            using var request = new HttpRequestMessage(path.EndsWith("accept") ? HttpMethod.Post : HttpMethod.Get, path);
            using var response = await fixture.Client.SendAsync(request, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
        using var forged = fixture.Request(HttpMethod.Get, "/api/loyalty/work/access");
        forged.Headers.Remove(GatewayHeaderConsts.XGatewayAuth);
        using var denied = await fixture.Client.SendAsync(forged, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        Assert.Empty(fixture.Bus.Invocations);
    }
    [Fact]
    public async Task DisabledByDefaultDoesNotInvokeAnyWriter()
    {
        await using var fixture = await Fixture.Start(false);
        using var request = fixture.Request(HttpMethod.Post, $"/api/loyalty/owner/businesses/{Guid.NewGuid()}/invitations",
            new { requestId = Guid.NewGuid(), recipientUserId = Guid.NewGuid(), pointIds = new[] { Guid.NewGuid() }, expiresAtUtc = DateTime.UtcNow.AddDays(1) });
        using var response = await fixture.Client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Contains("FEATURE_DISABLED", await response.Content.ReadAsStringAsync(Ct));
        Assert.Empty(fixture.Bus.Invocations);
    }
    [Fact]
    public async Task NormalSignedInUserCanReadWorkAccessWithoutGlobalOwnerRole()
    {
        await using var fixture = await Fixture.Start(true);
        fixture.Bus.Setup(b => b.InvokeAsync<Response<LoyaltyWorkPoint[]>>(It.IsAny<object>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync(Response<LoyaltyWorkPoint[]>.Success([]));
        using var request = fixture.Request(HttpMethod.Get, $"/api/loyalty/work/access?actorId={Guid.NewGuid()}");
        using var response = await fixture.Client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        fixture.Bus.Verify(b => b.InvokeAsync<Response<LoyaltyWorkPoint[]>>(
            It.Is<GetLoyaltyWorkAccessQuery>(x => x.ActorId == fixture.Actor), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()), Times.Once);
    }
    [Fact]
    public async Task InviteAcceptAndRevokeUseTrustedActorAndDoNotTrustBodyActor()
    {
        await using var fixture = await Fixture.Start(true);
        fixture.Bus.Setup(b => b.InvokeAsync<Response<LoyaltyInvitationDto>>(It.IsAny<object>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync(Response<LoyaltyInvitationDto>.Success(null!));
        fixture.Bus.Setup(b => b.InvokeAsync<Response<LoyaltyGrantDto>>(It.IsAny<object>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync(Response<LoyaltyGrantDto>.Success(null!));
        var business = Guid.NewGuid(); var recipient = Guid.NewGuid(); var id = Guid.NewGuid(); var requestId = Guid.NewGuid(); var point = Guid.NewGuid();
        var expiry = DateTime.UtcNow.AddDays(1);
        foreach (var (path, body) in new (string, object)[] {
            ($"owner/businesses/{business}/invitations", new { requestId, recipientUserId = recipient, pointIds = new[] { point }, expiresAtUtc = expiry, actorId = Guid.NewGuid() }),
            ($"invitations/{id}/accept", new { businessId = business, requestId, oneTimeToken = "synthetic", actorId = Guid.NewGuid() }),
            ($"owner/grants/{id}/revoke", new { businessId = business, requestId, expectedRevision = 0, actorId = Guid.NewGuid() }) })
        {
            using var request = fixture.Request(HttpMethod.Post, "/api/loyalty/" + path, body);
            using var response = await fixture.Client.SendAsync(request, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
        }
        fixture.Bus.Verify(b => b.InvokeAsync<Response<LoyaltyInvitationDto>>(It.Is<InviteLoyaltyStaffCommand>(x =>
            x.ActorId == fixture.Actor && x.BusinessId == business && x.RecipientUserId == recipient && x.PointIds.Single() == point),
            It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()), Times.Once);
        fixture.Bus.Verify(b => b.InvokeAsync<Response<LoyaltyGrantDto>>(new AcceptLoyaltyInvitationCommand(fixture.Actor, business, id, requestId, "synthetic"),
            It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()), Times.Once);
        fixture.Bus.Verify(b => b.InvokeAsync<Response<LoyaltyGrantDto>>(new RevokeLoyaltyGrantCommand(fixture.Actor, business, id, requestId, 0),
            It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()), Times.Once);
    }
    [Fact]
    public async Task AccessRevocationHasStableForbiddenCode()
    {
        await using var fixture = await Fixture.Start(true);
        fixture.Bus.Setup(b => b.InvokeAsync<Response<LoyaltyGrantDto>>(It.IsAny<object>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ThrowsAsync(new ForbiddenException("Work access changed.", "WORK_ACCESS_REVOKED"));
        using var request = fixture.Request(HttpMethod.Post, $"/api/loyalty/invitations/{Guid.NewGuid()}/accept",
            new { businessId = Guid.NewGuid(), requestId = Guid.NewGuid(), oneTimeToken = "synthetic" });
        using var response = await fixture.Client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("WORK_ACCESS_REVOKED", await response.Content.ReadAsStringAsync(Ct));
    }
    private sealed class Fixture(WebApplication app, HttpClient client, Mock<IMessageBus> bus) : IAsyncDisposable
    {
        private const string Secret = "loyalty-http-test-only-secret-at-least-32-characters";
        public Guid Actor { get; } = Guid.NewGuid();
        public HttpClient Client { get; } = client;
        public Mock<IMessageBus> Bus { get; } = bus;
        public static async Task<Fixture> Start(bool enabled)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions {
                ApplicationName = typeof(LoyaltyAccessController).Assembly.GetName().Name, EnvironmentName = "Testing" });
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> {
                ["GatewayAuth:SecretKey"] = Secret, ["Loyalty:AccessEnabled"] = enabled ? "true" : "false" });
            builder.Services.AddPresentation(builder.Configuration);
            var bus = new Mock<IMessageBus>(); builder.Services.AddSingleton(bus.Object);
            var app = builder.Build(); app.UseExceptionHandler(); app.UseAuthentication(); app.UseAuthorization(); app.MapControllers();
            await app.StartAsync(Ct);
            return new(app, new HttpClient { BaseAddress = new Uri(app.Urls.Single()) }, bus);
        }
        public HttpRequestMessage Request(HttpMethod method, string path, object? body = null)
        {
            var request = new HttpRequestMessage(method, path); request.AddGatewayAuthHeader(Secret);
            request.Headers.Add(GatewayHeaderConsts.XUserId, Actor.ToString()); request.Headers.Add(GatewayHeaderConsts.XUserRole, "User");
            if (body is not null) request.Content = JsonContent.Create(body);
            return request;
        }
        public async ValueTask DisposeAsync() { Client.Dispose(); await app.StopAsync(Ct); await app.DisposeAsync(); }
    }
}
