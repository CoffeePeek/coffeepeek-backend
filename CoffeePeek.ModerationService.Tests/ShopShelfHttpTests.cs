using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Contract.Dtos.PublicAddresses;
using CoffeePeek.Contract.Enums;
using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.Moderation.Application.Features.ShopChangeRequests;
using CoffeePeek.Moderation.Application.Services;
using CoffeePeek.ModerationService.Controllers;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.ModerationService.Telegram;
using Wolverine;

namespace CoffeePeek.ModerationService.Tests;

public sealed class ShopShelfHttpTests
{
    [Fact]
    public async Task SubmissionRequiresIdentityAndPreflight_RealSerializerUsesNamedEnums()
    {
        var ct = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        { ApplicationName = typeof(ShopChangeRequestsController).Assembly.GetName().Name, EnvironmentName = "Testing" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        const string key = "test-local-moderation-shelf-contract-only";
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["GatewayAuth:SecretKey"] = key });
        builder.Services.AddPresentation(builder.Configuration);
        var poller = builder.Services.Single(x => x.ImplementationType == typeof(TelegramModerationPoller));
        builder.Services.Remove(poller);
        var bus = DispatchProxy.Create<IMessageBus, Recorder>();
        var actor = Guid.NewGuid();
        var lookup = new Lookup();
        builder.Services.AddSingleton(bus);
        builder.Services.AddSingleton<IShopShelfPreflight>(lookup);
        builder.Services.AddSingleton<IOwnerEditorialShopPreflight>(lookup);
        builder.Services.AddSingleton(new PublicModerationService(lookup));
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync(ct);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        const string path = "/api/ShopChangeRequests";
        Task<HttpResponseMessage> Submit(object section, string shop = "corner") => client.PostAsJsonAsync(path, new
        {
            shop, section,
            payload = new { coffeeShelf = new { shelfVersion = new string('a', 64),
                items = new[] { new { coffeeSlug = "guji", weightGrams = 250, isAvailable = true } } } }
        }, ct);
        using var guest = await Submit("CoffeeShelf");
        Assert.Equal(HttpStatusCode.Unauthorized, guest.StatusCode);
        client.DefaultRequestHeaders.Add(GatewayHeaderConsts.XGatewayAuth, key);
        client.DefaultRequestHeaders.Add(GatewayHeaderConsts.XUserId, actor.ToString());
        client.DefaultRequestHeaders.Add(GatewayHeaderConsts.XUserRole, RoleConsts.User);
        lookup.RejectLookup = true;
        using (var unavailable = await Submit("CoffeeShelf"))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        lookup.RejectLookup = false;
        foreach (var failure in new[] { 404, 409, 400, 503 })
        {
            lookup.Status = failure;
            using var invalid = await Submit("CoffeeShelf");
            Assert.Equal(failure, (int)invalid.StatusCode);
        }
        Assert.Equal(0, ((Recorder)bus).Created);
        lookup.Status = 204;
        foreach (object section in new object[] { "CoffeeShelf", 8 })
        {
            using var created = await Submit(section, section is int ? "CoRnEr" : "corner");
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            using var json = JsonDocument.Parse(await created.Content.ReadAsStringAsync(ct));
            var data = json.RootElement.GetProperty("data");
            Assert.Equal("CoffeeShelf", data.GetProperty("section").GetString());
            Assert.Equal("Pending", data.GetProperty("status").GetString());
            Assert.Equal("guji", data.GetProperty("payload").GetProperty("coffeeShelf").GetProperty("items")[0]
                .GetProperty("coffeeSlug").GetString());
        }
        Assert.Equal(2, ((Recorder)bus).Created);
        Assert.Equal(actor, ((Recorder)bus).Actor);
        var decision = path + "/" + Guid.NewGuid() + "/status";
        using var denied = await client.PutAsJsonAsync(decision, new { status = "Approved" }, ct);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        client.DefaultRequestHeaders.Remove(GatewayHeaderConsts.XUserRole);
        client.DefaultRequestHeaders.Add(GatewayHeaderConsts.XUserRole, RoleConsts.Moderator);
        using var accepted = await client.PutAsJsonAsync(decision, new { status = "Approved" }, ct);
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);

        var detail = path + "/" + Guid.NewGuid();
        async Task<JsonElement> Read(string uri) => (await client.GetFromJsonAsync<JsonElement>(uri, ct)).GetProperty("data");
        Assert.False((await Read(detail)).TryGetProperty("shopSlug", out _));
        var queue = await Read(path + "?includeShopSlug=true");
        Assert.Equal("corner", queue.GetProperty("items")[0].GetProperty("shopSlug").GetString());
        Assert.False(queue.GetProperty("items")[1].TryGetProperty("shopSlug", out _));
        Assert.Equal("corner", (await Read(detail + "?includeShopSlug=true")).GetProperty("shopSlug").GetString());
        lookup.RejectLookup = true;
        Assert.False((await Read(detail + "?includeShopSlug=true")).TryGetProperty("shopSlug", out _));
    }

    private sealed class Lookup : IPublicAddressLookup, IShopShelfPreflight, IOwnerEditorialShopPreflight
    {
        private readonly PublicAddressMetadata shop = new(Guid.NewGuid(), "corner", "/shops/corner", 1);
        public int Status { get; set; }
        public bool RejectLookup { get; set; }
        public Task<int> ValidateAsync(Guid shopId, string slug, ShopCoffeeShelfChange change, CancellationToken ct)
        {
            Assert.Equal(shop.EntityId, shopId);
            Assert.Equal(shop.Slug, slug);
            return Task.FromResult(Status);
        }
        Task<int> IOwnerEditorialShopPreflight.ValidateAsync(Guid shopId, Guid ownerId,
            OwnerEditorialShopChange change, CancellationToken ct) =>
            throw new InvalidOperationException("Shelf review must not use the editorial preflight.");

        public Task<PublicAddressMetadata?> ResolveAsync(string kind, string slug, CancellationToken ct) =>
            RejectLookup
                ? Task.FromException<PublicAddressMetadata?>(new Polly.CircuitBreaker.BrokenCircuitException())
                : Task.FromResult<PublicAddressMetadata?>(shop);
        public Task<Guid[]> ResolveIdsAsync(string kind, string[] slugs, CancellationToken ct) => throw new NotSupportedException();
        public Task<PublicAddressMetadata[]> GetByIdsAsync(string kind, Guid[] ids, CancellationToken ct) =>
            RejectLookup
                ? Task.FromException<PublicAddressMetadata[]>(new Polly.CircuitBreaker.BrokenCircuitException())
                : Task.FromResult<PublicAddressMetadata[]>(kind == "shops" && ids.Length > 0
                    ? [shop with { EntityId = ids[0] }] : []);
    }

    public class Recorder : DispatchProxy
    {
        public int Created { get; private set; }
        public Guid Actor { get; private set; }
        protected override object Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (args![0] is GetShopChangeRequestsQuery)
            {
                ShopChangeRequestDto Item() => new(Guid.NewGuid(), Guid.NewGuid(), Actor, ShopChangeSection.CoffeeShelf,
                    new(), ModerationStatus.Pending, null, null, null, DateTime.UtcNow, null);
                return Task.FromResult(Response<ShopChangeRequestPageDto>.Success(new([Item(), Item()], 2, 1, 1, 20)));
            }
            if (args[0] is GetShopChangeRequestQuery query)
                return Task.FromResult(Response<ShopChangeRequestDto>.Success(new(query.RequestId, Guid.NewGuid(),
                    Actor, ShopChangeSection.CoffeeShelf, new(), ModerationStatus.Pending, null, null, null, DateTime.UtcNow, null)));
            if (args[0] is DecideShopChangeRequestCommand)
                return Task.FromResult(new Response { IsSuccess = true, StatusCode = 202 });
            var command = Assert.IsType<CreateShopChangeRequestCommand>(args[0]);
            Created++;
            Actor = command.UserId;
            return Task.FromResult(Response<ShopChangeRequestDto>.Success(new(Guid.NewGuid(), command.ShopId,
                Actor, command.Section, command.Payload, ModerationStatus.Pending, null, null, null, DateTime.UtcNow, null)));
        }
    }
}
