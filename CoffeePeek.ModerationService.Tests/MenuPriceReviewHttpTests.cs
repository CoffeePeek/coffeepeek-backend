using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using CoffeePeek.Contract.Catalog;
using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Contract.Dtos.Menu;
using CoffeePeek.Contract.Enums;
using CoffeePeek.Contract.Events.Moderation;
using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.Moderation.Application.Features.ShopChangeRequests;
using CoffeePeek.Moderation.Application.Services;
using CoffeePeek.Moderation.Domain.Entities;
using CoffeePeek.ModerationService.Controllers;
using CoffeePeek.ModerationService.Telegram;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Testing;
using CoffeeShop.Moderation.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Wolverine;
using DomainSection = CoffeePeek.Moderation.Domain.Aggregates.ShopChangeRequestAggregate.ShopChangeSection;
using ShopChangeRequest = CoffeePeek.Moderation.Domain.Aggregates.ShopChangeRequestAggregate.ShopChangeRequest;

namespace CoffeePeek.ModerationService.Tests;

[Trait("Category", LivePostgresServer.Category)]
public sealed class MenuPriceReviewHttpTests(GeocodingLiveDatabase fixture) : IClassFixture<GeocodingLiveDatabase>
{
    [Theory]
    [InlineData(RoleConsts.Moderator)]
    [InlineData(RoleConsts.Admin)]
    public async Task OnlyTheViewedPendingMenuCanBeCorrected_OriginalAndDecisionSurviveReload(string role)
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        var ct = TestContext.Current.CancellationToken;
        var retained = Guid.NewGuid();
        var proposal = new ShopChangePayloadDto(Menu: new([
            new("latte", MenuItemAvailability.Present, 65m),
            new("espresso", MenuItemAvailability.Present, 5m),
            new("raf", MenuItemAvailability.Absent, null)
        ], [retained], [], 42));
        var request = ShopChangeRequest.Create(Guid.NewGuid(), Guid.NewGuid(), DomainSection.Menu,
            ShopChangeRequestPayload.Serialize(ShopChangeSection.Menu, proposal));
        var other = ShopChangeRequest.Create(request.ShopId, request.SubmittedByUserId, DomainSection.Description,
            ShopChangeRequestPayload.Serialize(ShopChangeSection.Description, new(Description: "Original")));
        await using (var seed = fixture.Context())
        {
            seed.AddRange(request, other);
            await seed.SaveChangesAsync(ct);
        }

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        { ApplicationName = typeof(ShopChangeRequestsController).Assembly.GetName().Name, EnvironmentName = "Testing" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        const string key = "test-local-moderation-menu-contract-only";
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["GatewayAuth:SecretKey"] = key });
        builder.Services.AddPresentation(builder.Configuration);
        builder.Services.Remove(builder.Services.Single(x => x.ImplementationType == typeof(TelegramModerationPoller)));
        var bus = DispatchProxy.Create<IMessageBus, HandlerBus>();
        var recorder = (HandlerBus)bus;
        recorder.Database = fixture;
        builder.Services.AddSingleton(bus);
        builder.Services.AddSingleton<IMenuDrinkCatalog>(new Catalog());
        builder.Services.AddSingleton(new PublicModerationService(null!)); // No public projection on moderator routes.
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync(ct);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        var path = $"/api/ShopChangeRequests/{request.Id}";
        async Task<JsonElement> Read() => (await client.GetFromJsonAsync<JsonElement>(path, ct)).GetProperty("data");
        async Task<HttpStatusCode> Put(object body, string? target = null)
        {
            using var response = await client.PutAsJsonAsync((target ?? path) + "/approve-menu", body, ct);
            return response.StatusCode;
        }

        var actor = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Unauthorized, await Put(new { }));
        client.DefaultRequestHeaders.Add(GatewayHeaderConsts.XGatewayAuth, key);
        client.DefaultRequestHeaders.Add(GatewayHeaderConsts.XUserId, actor.ToString());
        client.DefaultRequestHeaders.Add(GatewayHeaderConsts.XUserRole, RoleConsts.User);
        Assert.Equal(HttpStatusCode.Forbidden, await Put(new { }));
        client.DefaultRequestHeaders.Remove(GatewayHeaderConsts.XUserRole);
        client.DefaultRequestHeaders.Add(GatewayHeaderConsts.XUserRole, role);
        var pending = await Read();
        Assert.Equal("Menu", pending.GetProperty("section").GetString());
        Assert.Equal("Present", pending.GetProperty("payload").GetProperty("menu").GetProperty("items")[0].GetProperty("availability").GetString());
        var token = pending.GetProperty("menuReviewToken").GetString()!;
        var edit = new ApproveMenuCorrection(token, [new("latte", 6.50m)]);
        Assert.Equal(HttpStatusCode.BadRequest, await Put(edit, $"/api/ShopChangeRequests/{other.Id}"));
        Assert.Equal(HttpStatusCode.Conflict, await Put(edit with { MenuReviewToken = "stale" }));
        Assert.Equal(HttpStatusCode.BadRequest, await Put(new { menuReviewToken = token, edit.Prices, shopId = Guid.NewGuid() }));
        foreach (MenuPriceEdit[] invalid in new MenuPriceEdit[][]
        {
            [], [new("raf", 8)], [new("extra", 3)], [new("latte", 3), new("LATTE", 4)],
            [new("latte", 0)], [new("latte", 65)], [new("latte", 1.001m)], [new("latte", 100_000_000)]
        })
            Assert.Equal(HttpStatusCode.BadRequest, await Put(edit with { Prices = invalid }));
        Assert.Empty(recorder.Approvals);

        await using var competing = fixture.Context();
        var stale = (await new ShopChangeRequestRepository(competing).GetByIdAsync(request.Id, ct))!;
        Assert.Equal(HttpStatusCode.OK, await Put(edit));
        stale.Reject(Guid.NewGuid(), "Competing decision", DateTime.UtcNow);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => competing.SaveChangesAsync(ct));
        Assert.Equal(HttpStatusCode.Conflict, await Put(edit));
        var outbound = Assert.Single(recorder.Approvals);
        Assert.Equal(actor, outbound.ApprovedByUserId);
        Assert.Equal(request.SubmittedByUserId, outbound.SubmittedByUserId);
        Assert.Equal(42, outbound.Payload.Menu!.ExpectedInputRevision);
        Assert.Equal(retained, Assert.Single(outbound.Payload.Menu.RetainedPhotoIds));
        Assert.Equal(6.5m, outbound.Payload.Menu.Items[0].Price);
        Assert.Equal(proposal.Menu!.Items.Skip(1), outbound.Payload.Menu.Items.Skip(1));

        var closed = await Read();
        Assert.False(closed.TryGetProperty("menuReviewToken", out _));
        Assert.Equal("Approved", closed.GetProperty("status").GetString());
        Assert.Equal(65, closed.GetProperty("payload").GetProperty("menu").GetProperty("items")[0].GetProperty("price").GetDecimal());
        var correction = Assert.Single(closed.GetProperty("menuCorrections").EnumerateArray());
        Assert.Equal("latte", correction.GetProperty("slug").GetString());
        Assert.Equal(65, correction.GetProperty("originalPrice").GetDecimal());
        Assert.Equal(6.5m, correction.GetProperty("price").GetDecimal());
        await using var verify = fixture.Context();
        var audit = await verify.ModerationAuditLogs.SingleAsync(x => x.EntityId == request.Id, ct);
        Assert.Equal(actor, audit.ModeratorUserId);
        Assert.Equal(ModerationAuditAction.Approved, audit.Action);
        Assert.Equal("Corrected menu prices: 1.", audit.Comment);

        // A decision isn't a publication receipt. A stale revision can be rejected later by Shops.
        var failure = new CoffeePeek.Contract.Events.Shops.ShopChangeRequestApplyFailedV1(
            request.Id, request.ShopId, "Menu changed after submission.", DateTime.UtcNow);
        await CoffeePeek.Moderation.Infrastructure.Consumers.ShopChangeRequestApplyFailedHandler.Handle(failure,
            new ShopChangeRequestRepository(verify),
            new CoffeePeek.Shared.Persistence.Data.UnitOfWork<CoffeeShop.Moderation.Persistence.Configuration.ModerationDbContext>(verify),
            bus, ct);
        var rejected = await Read();
        Assert.Equal("Rejected", rejected.GetProperty("status").GetString());
        Assert.Contains("Menu changed", rejected.GetProperty("rejectionReason").GetString());
        Assert.Equal(6.5m, Assert.Single(rejected.GetProperty("menuCorrections").EnumerateArray()).GetProperty("price").GetDecimal());
        Assert.Equal(HttpStatusCode.Conflict, await Put(edit));
    }

    private sealed class Catalog : IMenuDrinkCatalog
    {
        public Task<CoffeeDrinkDefinitionDto[]> GetActiveAsync(CancellationToken ct) => Task.FromResult(StandardCoffeeDrinks.All);
    }

    // Exercise real handlers and repositories; capture outbound messages instead of delivering them over RabbitMQ.
    public class HandlerBus : DispatchProxy
    {
        public GeocodingLiveDatabase Database { get; set; } = null!;
        public List<ShopChangeRequestApprovedV1> Approvals { get; } = [];

        protected override object Invoke(MethodInfo? targetMethod, object?[]? args) => args![0] switch
        {
            GetShopChangeRequestQuery query => Get(query, TestContext.Current.CancellationToken),
            DecideShopChangeRequestCommand decision => Decide(decision, TestContext.Current.CancellationToken),
            ModerationDecisionChanged => ValueTask.CompletedTask,
            _ => throw new NotSupportedException()
        };

        private async Task<Response<ShopChangeRequestDto>> Get(GetShopChangeRequestQuery query, CancellationToken ct)
        {
            await using var db = Database.Context();
            return await GetShopChangeRequestHandler.Handle(query, new ShopChangeRequestRepository(db), ct);
        }

        private async Task<Response> Decide(DecideShopChangeRequestCommand decision, CancellationToken ct)
        {
            await using var db = Database.Context();
            var (response, message) = await DecideShopChangeRequestHandler.Handle(decision,
                new ShopChangeRequestRepository(db), new ModerationAuditLogRepository(db), (IMessageBus)this, ct);
            await db.SaveChangesAsync(ct);
            if (message is not null) Approvals.Add(Assert.IsType<ShopChangeRequestApprovedV1>(message));
            return response;
        }
    }
}
