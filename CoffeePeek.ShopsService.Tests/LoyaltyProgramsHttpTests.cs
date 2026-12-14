using System.Net;
using System.Net.Http.Json;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.ShopsService.Controllers;
using JasperFx.CodeGeneration;
using Moq;
using Wolverine;
namespace CoffeePeek.ShopsService.Tests;
public sealed partial class LoyaltyProgramsHttpTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    [Fact]
    public async Task GuestCanReadOnlyPublishedQuerySurfaceButPrivateRoutesRequireTrustedIdentity()
    {
        await using var f = await Fixture.Start(true);
        f.Bus.Setup(x => x.InvokeAsync<Response<LoyaltyPublicProgramDto>>(It.IsAny<object>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync(Response<LoyaltyPublicProgramDto>.Success(Public()));
        foreach (var path in new[] { $"/api/loyalty/programs/{Guid.NewGuid()}", "/api/loyalty/programs/by-shop/synthetic" })
        {
            using var response = await f.Client.GetAsync(path, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync(Ct);
            Assert.DoesNotContain("draft", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("ownerUserId", body, StringComparison.OrdinalIgnoreCase);
        }
        foreach (var path in new[] { "/api/loyalty/me/wallet", $"/api/loyalty/owner/programs/{Guid.NewGuid()}", $"/api/loyalty/me/memberships/{Guid.NewGuid()}/history" })
        {
            using var response = await f.Client.GetAsync(path, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
        using var forged = f.Request(HttpMethod.Get, "/api/loyalty/me/wallet");
        forged.Headers.Remove(GatewayHeaderConsts.XGatewayAuth);
        using var denied = await f.Client.SendAsync(forged, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        Assert.Equal(2, f.Bus.Invocations.Count);
    }
    [Fact]
    public async Task ProgramsApiIsDisabledByDefaultForPublicAndPrivateCalls()
    {
        await using var f = await Fixture.Start(false);
        using var publicResult = await f.Client.GetAsync($"/api/loyalty/programs/{Guid.NewGuid()}", Ct);
        using var privateRequest = f.Request(HttpMethod.Get, "/api/loyalty/me/wallet");
        using var privateResult = await f.Client.SendAsync(privateRequest, Ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, publicResult.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, privateResult.StatusCode);
        Assert.Empty(f.Bus.Invocations);
    }
    [Fact]
    public async Task JoinWalletAndHistoryAlwaysUseAuthenticatedAccountAndNoStore()
    {
        await using var f = await Fixture.Start(true);
        f.Success<LoyaltyCardDto>(); f.Success<LoyaltyWalletPage>(); f.Success<LoyaltyHistoryPage>();
        var program = Guid.NewGuid(); var member = Guid.NewGuid(); var request = Guid.NewGuid();
        using (var call = f.Request(HttpMethod.Post, $"/api/loyalty/programs/{program}/memberships", new { requestId = request, actorId = Guid.NewGuid() }))
        using (var response = await f.Client.SendAsync(call, Ct)) Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        foreach (var path in new[] { "/api/loyalty/me/wallet?limit=1", $"/api/loyalty/me/memberships/{member}/history?limit=1" })
        {
            using var call = f.Request(HttpMethod.Get, path + "&actorId=" + Guid.NewGuid());
            using var response = await f.Client.SendAsync(call, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode); Assert.True(response.Headers.CacheControl?.NoStore);
        }
        f.Bus.Verify(x => x.InvokeAsync<Response<LoyaltyCardDto>>(new JoinLoyaltyProgramCommand(f.Actor, program, request), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()), Times.Once);
        f.Bus.Verify(x => x.InvokeAsync<Response<LoyaltyWalletPage>>(new GetLoyaltyWalletQuery(f.Actor, null, 1), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()), Times.Once);
        f.Bus.Verify(x => x.InvokeAsync<Response<LoyaltyHistoryPage>>(new GetLoyaltyHistoryQuery(f.Actor, member, null, 1), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()), Times.Once);
    }
    [Fact]
    public async Task DraftDefaultsAndOwnerActorAreServerControlled()
    {
        await using var f = await Fixture.Start(true); f.Success<LoyaltyOwnerProgramDto>(); f.Success<LoyaltyBusinessDto>();
        var business = Guid.NewGuid(); var point = Guid.NewGuid(); var drink = Guid.NewGuid();
        using var request = f.Request(HttpMethod.Post, $"/api/loyalty/owner/businesses/{business}/programs/drafts", new {
            requestId = Guid.NewGuid(), actorId = Guid.NewGuid(), rules = new { name = "Rules", threshold = 6, eligibleDrinkIds = new[] { drink }, rewardDrinkIds = new[] { drink }, pointIds = new[] { point } } });
        using var response = await f.Client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        f.Bus.Verify(x => x.InvokeAsync<Response<LoyaltyOwnerProgramDto>>(It.Is<CreateLoyaltyProgramCommand>(c => c.ActorId == f.Actor && c.BusinessId == business &&
            !c.Rules.DiscountedAccrual && c.Rules.RewardValidityDays == 90), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()), Times.Once);
    }
    [Fact]
    public async Task ManagementRoutesDispatchCommandsAndPreserveRevisionAndScope()
    {
        await using var f = await Fixture.Start(true);
        f.Success<LoyaltyOwnerProgramDto>(); f.Success<LoyaltyCampaignDto>(); f.Success<LoyaltyBusinessDto>();
        var id = Guid.NewGuid(); var business = Guid.NewGuid(); var requestId = Guid.NewGuid(); var point = Guid.NewGuid(); var drink = Guid.NewGuid();
        var rule = new { name = "Rules", threshold = 6, eligibleDrinkIds = new[] { drink }, rewardDrinkIds = new[] { drink }, pointIds = new[] { point } };
        var terms = new { name = "Offer", kind = "Percent", discountPercent = 20, drinkIds = new[] { drink }, pointIds = new[] { point }, limit = 10, expiresAtUtc = DateTime.UtcNow.AddDays(1) };
        foreach (var (method, path, body) in new (HttpMethod, string, object)[] {
            (HttpMethod.Post, "owner/businesses", new { requestId, title = "Group", shopIds = new[] { Guid.NewGuid() }, actorId = Guid.NewGuid() }),
            (HttpMethod.Put, $"owner/programs/{id}/draft", new { businessId = business, requestId, expectedRevision = 3, rules = rule }),
            (HttpMethod.Post, $"owner/programs/{id}/publish", new { businessId = business, requestId, expectedRevision = 3 }),
            (HttpMethod.Post, $"owner/programs/{id}/pause", new { businessId = business, requestId, expectedRevision = 3 }),
            (HttpMethod.Post, $"owner/programs/{id}/resume", new { businessId = business, requestId, expectedRevision = 3 }),
            (HttpMethod.Post, $"owner/programs/{id}/campaigns", new { businessId = business, requestId, terms }),
            (HttpMethod.Put, $"owner/campaigns/{id}/draft", new { businessId = business, requestId, expectedRevision = 3, terms }),
            (HttpMethod.Post, $"owner/campaigns/{id}/publish", new { businessId = business, requestId, expectedRevision = 3 }),
            (HttpMethod.Post, $"owner/campaigns/{id}/stop-issuance", new { businessId = business, requestId, expectedRevision = 3 }) })
        {
            using var call = f.Request(method, "/api/loyalty/" + path, body); using var response = await f.Client.SendAsync(call, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        f.Bus.Verify(x => x.InvokeAsync<Response<LoyaltyOwnerProgramDto>>(new PublishLoyaltyProgramCommand(f.Actor, business, id, requestId, 3), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()), Times.Once);
        f.Bus.Verify(x => x.InvokeAsync<Response<LoyaltyOwnerProgramDto>>(new PauseLoyaltyProgramCommand(f.Actor, business, id, requestId, 3, false), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()), Times.Once);
        f.Bus.Verify(x => x.InvokeAsync<Response<LoyaltyCampaignDto>>(new StopLoyaltyCampaignCommand(f.Actor, business, id, requestId, 3), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()), Times.Once);
    }
    [Fact]
    public async Task OversizedManagementRequestIsRejectedBeforeCommandDispatch()
    {
        await using var f = await Fixture.Start(true); f.Success<LoyaltyBusinessDto>();
        using var request = f.Request(HttpMethod.Post, "/api/loyalty/owner/businesses", new { requestId = Guid.NewGuid(), title = new string('x', 70000), shopIds = new[] { Guid.NewGuid() } });
        using var response = await f.Client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Empty(f.Bus.Invocations);
    }
    [Fact]
    public async Task OwnerDiscoveryListsUseTrustedActorAndPageParameters()
    {
        await using var f = await Fixture.Start(true);
        f.Success<LoyaltyPage<LoyaltyBusinessDto>>(); f.Success<LoyaltyPage<LoyaltyProgramSummary>>(); f.Success<LoyaltyPage<LoyaltyCampaignDto>>();
        var business = Guid.NewGuid(); var program = Guid.NewGuid();
        foreach (var path in new[] { "owner/businesses?limit=2", $"owner/businesses/{business}/programs?limit=2", $"owner/programs/{program}/campaigns?businessId={business}&limit=2" })
        {
            using var request = f.Request(HttpMethod.Get, "/api/loyalty/" + path + "&actorId=" + Guid.NewGuid());
            using var response = await f.Client.SendAsync(request, Ct); Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        f.Bus.Verify(x => x.InvokeAsync<Response<LoyaltyPage<LoyaltyBusinessDto>>>(new GetOwnerLoyaltyBusinessesQuery(f.Actor, null, 2), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()), Times.Once);
        f.Bus.Verify(x => x.InvokeAsync<Response<LoyaltyPage<LoyaltyProgramSummary>>>(new GetOwnerLoyaltyProgramsQuery(f.Actor, business, null, 2), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()), Times.Once);
    }
    private static LoyaltyPublicProgramDto Public() => new(Guid.NewGuid(), Guid.NewGuid(), "Published", LoyaltyProgramStatus.Active,
        new(Guid.NewGuid(), 1, 6, [Guid.NewGuid()], [Guid.NewGuid()], [Guid.NewGuid()], false, 90), [], [], DateTime.UtcNow);
    private sealed class Fixture(WebApplication app, HttpClient client, Mock<IMessageBus> bus) : IAsyncDisposable
    {
        private const string Secret = "program-http-test-only-secret-at-least-32-characters";
        public Guid Actor { get; } = Guid.NewGuid(); public HttpClient Client { get; } = client; public Mock<IMessageBus> Bus { get; } = bus;
        public void Success<T>() => Bus.Setup(x => x.InvokeAsync<Response<T>>(It.IsAny<object>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>())).ReturnsAsync(Response<T>.Success(default!));
        public static async Task<Fixture> Start(bool enabled, bool access = false, bool presentations = false,
            bool claims = false, bool orders = false, ILoyaltyOrderStore? orderStore = null)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = typeof(LoyaltyProgramsController).Assembly.GetName().Name, EnvironmentName = "Testing" });
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["GatewayAuth:SecretKey"] = Secret, ["Loyalty:ProgramsEnabled"] = enabled.ToString(),
                ["Loyalty:OrdersEnabled"] = orders.ToString(), ["Loyalty:ClaimsEnabled"] = claims.ToString(), ["Loyalty:AccessEnabled"] = access.ToString(), ["Loyalty:PresentationsEnabled"] = presentations.ToString() });
            builder.Services.AddPresentation(builder.Configuration);
            var bus = new Mock<IMessageBus>();
            if (orderStore is null) builder.Services.AddSingleton(bus.Object);
            else
            {
                builder.Services.AddSingleton(orderStore);
                builder.Host.UseWolverine(options =>
                {
                    options.ApplicationAssembly = typeof(LoyaltyOrdersController).Assembly;
                    options.Discovery.DisableConventionalDiscovery();
                    options.Discovery.IncludeType(typeof(LoyaltyOrderHandler));
                    options.CodeGeneration.TypeLoadMode = TypeLoadMode.Static;
                    options.CodeGeneration.AlwaysUseServiceLocationFor(typeof(ILoyaltyOrderStore));
                });
            }
            var app = builder.Build(); app.UseExceptionHandler(); app.UseAuthentication(); app.UseAuthorization(); app.MapControllers(); await app.StartAsync(Ct);
            return new(app, new HttpClient { BaseAddress = new Uri(app.Urls.Single()) }, bus);
        }
        public HttpRequestMessage Request(HttpMethod method, string path, object? body = null)
        {
            var call = new HttpRequestMessage(method, path); call.AddGatewayAuthHeader(Secret); call.Headers.Add(GatewayHeaderConsts.XUserId, Actor.ToString()); call.Headers.Add(GatewayHeaderConsts.XUserRole, "User");
            if (body is not null) call.Content = JsonContent.Create(body); return call;
        }
        public async ValueTask DisposeAsync() { Client.Dispose(); await app.StopAsync(Ct); await app.DisposeAsync(); }
    }
}
