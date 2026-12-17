using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoffeePeek.Contract.Dtos.EditorialCollections;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shops.Application.Features.EditorialCollections;
using CoffeePeek.ShopsService;
using CoffeePeek.ShopsService.Controllers;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Moq;
using Wolverine;

namespace CoffeePeek.ShopsService.Tests;

public sealed class EditorialCollectionWireAcceptanceTests : IAsyncLifetime
{
    private const string BaseRoute = "/api/admin/editorial-collections";
    private const string Secret = "editorial-wire-tests-trusted-gateway-2026";
    private readonly Mock<IEditorialCollectionsStore> store = new();
    private readonly Mock<IMessageBus> bus = new();
    private WebApplication app = null!;
    private HttpClient client = null!;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(DiscoveryController).Assembly.GetName().Name,
            EnvironmentName = "Testing"
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["GatewayAuth:SecretKey"] = Secret });
        builder.Services.AddPresentation(builder.Configuration);
        builder.Services.AddSingleton(store.Object);
        builder.Services.AddSingleton(bus.Object);
        app = builder.Build();
        app.UseExceptionHandler();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync(Ct);
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        client = new HttpClient { BaseAddress = new Uri(address) };
    }

    public async ValueTask DisposeAsync()
    {
        client.Dispose();
        await app.StopAsync();
        await app.DisposeAsync();
    }

    [Theory]
    [InlineData("", 401)]
    [InlineData(RoleConsts.User, 403)]
    [InlineData(RoleConsts.Employee, 403)]
    public async Task PrivateEditorAndWritesRequireModerationRole(string role, int status)
    {
        if (role.Length != 0) Authenticate(Guid.NewGuid(), role);
        var id = Guid.NewGuid();
        foreach (var route in new[] { BaseRoute, $"{BaseRoute}/{id}", $"{BaseRoute}/{id}/history", $"{BaseRoute}/{id}/preview", $"{BaseRoute}/shop-options" })
        {
            using var response = await client.GetAsync(route, Ct);
            Assert.Equal(status, (int)response.StatusCode);
        }
        using var write = await client.PostAsJsonAsync(BaseRoute, new { requestId = Guid.NewGuid(), draft = new { titleRu = "За фильтром" } }, Ct);
        Assert.Equal(status, (int)write.StatusCode);
        store.VerifyNoOtherCalls();
        bus.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task SpoofedIdentityWithoutGatewaySecretCannotCreateCollection()
    {
        client.DefaultRequestHeaders.Add(GatewayHeaderConsts.XUserId, Guid.NewGuid().ToString());
        client.DefaultRequestHeaders.Add(GatewayHeaderConsts.XUserRole, RoleConsts.Admin);
        using var response = await client.PostAsJsonAsync(BaseRoute, new { requestId = Guid.NewGuid(), draft = new { titleRu = "Подборка" } }, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        bus.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(RoleConsts.Moderator)]
    [InlineData(RoleConsts.Admin)]
    public async Task CreateUsesTrustedActorAndReturnsSavedDraftEnvelope(string role)
    {
        var actor = Guid.NewGuid();
        var requestId = Guid.NewGuid();
        var id = Guid.NewGuid();
        Authenticate(actor, role);
        bus.Setup(b => b.InvokeAsync<EditorialCollectionAdminDto>(It.IsAny<CreateEditorialCollectionCommand>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync(new EditorialCollectionAdminDto { Id = id, Revision = 1, Draft = new() { TitleRu = "За фильтром", Scope = "Global" } });
        using var response = await client.PostAsJsonAsync(BaseRoute,
            new { requestId, actorId = Guid.NewGuid(), draft = new { titleRu = "За фильтром", scope = "Global", items = Array.Empty<object>() } }, Ct);
        Assert.True(response.IsSuccessStatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var data = json.RootElement.GetProperty("data");
        Assert.True(json.RootElement.GetProperty("isSuccess").GetBoolean());
        Assert.Equal(id, data.GetProperty("id").GetGuid());
        Assert.Equal("Draft", data.GetProperty("status").GetString());
        Assert.Equal("За фильтром", data.GetProperty("draft").GetProperty("titleRu").GetString());
        bus.Verify(b => b.InvokeAsync<EditorialCollectionAdminDto>(
            It.Is<CreateEditorialCollectionCommand>(c => c.ActorId == actor && c.Request.RequestId == requestId && c.Request.Draft.Scope == "Global"),
            It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()), Times.Once);
    }

    [Fact]
    public async Task PublicFeedIsGuestReadableAndForwardsScopeLocaleAndCursorWithoutIdentity()
    {
        var publishedId = Guid.NewGuid();
        store.Setup(s => s.ListPublicAsync("minsk", true, null, 2, "be", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EditorialCollectionPage { Items = [new() { Slug = "filter", CanonicalPath = "/picks/filter", Title = "Фільтр", VisibleShopCount = 3, PublishedRevisionId = publishedId }] });
        using var response = await client.GetAsync("/api/v1/editorial-collections?citySlug=minsk&includeGlobal=true&limit=2&locale=be", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString() ?? "");
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var item = Assert.Single(json.RootElement.GetProperty("data").GetProperty("items").EnumerateArray());
        Assert.Equal("/picks/filter", item.GetProperty("canonicalPath").GetString());
        Assert.Equal(3, item.GetProperty("visibleShopCount").GetInt32());
        Assert.Equal(publishedId, item.GetProperty("publishedRevisionId").GetGuid());
        Assert.False(item.TryGetProperty("draft", out _));
        Assert.False(item.TryGetProperty("updatedBy", out _));
        store.VerifyAll();
    }

    [Fact]
    public async Task ConcurrentSaveReturnsConflictCodeAndCurrentRevision()
    {
        Authenticate(Guid.NewGuid(), RoleConsts.Moderator);
        var id = Guid.NewGuid();
        bus.Setup(b => b.InvokeAsync<EditorialCollectionAdminDto>(It.IsAny<SaveEditorialCollectionCommand>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ThrowsAsync(new EditorialCollectionException("Collection changed; reload before saving.", 409, "REVISION_CONFLICT", 7));
        using var response = await client.PutAsJsonAsync($"{BaseRoute}/{id}",
            new { requestId = Guid.NewGuid(), expectedRevision = 3, draft = new { titleRu = "Новые кофейни" } }, Ct);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("REVISION_CONFLICT", json.RootElement.GetProperty("errorCode").GetString());
        Assert.Equal(7, json.RootElement.GetProperty("data").GetProperty("revision").GetInt64());
    }

    private void Authenticate(Guid actor, string role)
    {
        client.DefaultRequestHeaders.Clear();
        client.DefaultRequestHeaders.Add(GatewayHeaderConsts.XGatewayAuth, Secret);
        client.DefaultRequestHeaders.Add(GatewayHeaderConsts.XUserId, actor.ToString());
        client.DefaultRequestHeaders.Add(GatewayHeaderConsts.XUserRole, role);
    }
}
