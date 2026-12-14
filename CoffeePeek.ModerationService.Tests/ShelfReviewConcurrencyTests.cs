using CoffeePeek.Moderation.Domain.Aggregates.ShopChangeRequestAggregate;
using CoffeePeek.Moderation.Domain.Common.Enums;
using CoffeePeek.Testing;
using CoffeePeek.Contract.Events.Moderation;
using CoffeePeek.Contract.Events.Shops;
using CoffeePeek.Moderation.Infrastructure.Consumers;
using CoffeePeek.Shared.Persistence.Data;
using CoffeeShop.Moderation.Persistence.Configuration;
using System.Reflection;
using Wolverine;
using CoffeeShop.Moderation.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.ModerationService.Tests;

[Trait("Category", LivePostgresServer.Category)]
public sealed class ShelfReviewConcurrencyTests : IClassFixture<GeocodingLiveDatabase>
{
    private readonly GeocodingLiveDatabase fixture;
    public ShelfReviewConcurrencyTests(GeocodingLiveDatabase fixture)
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        this.fixture = fixture;
    }

    [Fact]
    public async Task OnlyOneModeratorCanReserveAnInFlightSuggestion()
    {
        var ct = TestContext.Current.CancellationToken;
        var request = ShopChangeRequest.Create(Guid.NewGuid(), Guid.NewGuid(), ShopChangeSection.CoffeeShelf, "{}");
        await using (var seed = fixture.Context())
        {
            seed.Add(request);
            await seed.SaveChangesAsync(ct);
        }
        await using var a = fixture.Context();
        await using var b = fixture.Context();
        var left = (await new ShopChangeRequestRepository(a).GetByIdAsync(request.Id, ct))!;
        var right = (await new ShopChangeRequestRepository(b).GetByIdAsync(request.Id, ct))!;
        var moderator = Guid.NewGuid();
        left.BeginShelfReview(moderator, DateTime.UtcNow);
        right.BeginShelfReview(Guid.NewGuid(), DateTime.UtcNow);
        await a.SaveChangesAsync(ct);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => b.SaveChangesAsync(ct));
        await using var verify = fixture.Context();
        var stored = (await new ShopChangeRequestRepository(verify).GetByIdAsync(request.Id, ct))!;
        Assert.Equal(ModerationStatus.Pending, stored.Status);
        Assert.Equal(moderator, stored.ReviewedByUserId);
        var bus = DispatchProxy.Create<IMessageBus, EventRecorder>();
        var receipt = new ShopCoffeeShelfChangeResultV1(request.Id, request.ShopId, moderator, "Shelf changed.", DateTime.UtcNow);
        Task Deliver(ShopCoffeeShelfChangeResultV1 incoming) => ShopCoffeeShelfChangeResultHandler.Handle(incoming,
            new ShopChangeRequestRepository(verify), new ModerationAuditLogRepository(verify), new UnitOfWork<ModerationDbContext>(verify), bus, ct);
        await Deliver(receipt with { ShopId = Guid.NewGuid() });
        await Deliver(receipt with { ReviewerId = Guid.NewGuid() });
        Assert.Equal(0, ((EventRecorder)bus).Published);
        await Deliver(receipt);
        await Deliver(receipt);
        Assert.Equal(1, ((EventRecorder)bus).Published);
        await using var final = fixture.Context();
        var closed = (await new ShopChangeRequestRepository(final).GetByIdAsync(request.Id, ct))!;
        var audit = await final.ModerationAuditLogs.SingleAsync(x => x.EntityId == request.Id, ct);
        Assert.Equal(CoffeePeek.Moderation.Domain.Entities.ModerationAuditAction.Rejected, audit.Action);
        Assert.Equal(moderator, audit.ModeratorUserId);
        Assert.Equal(ModerationStatus.Rejected, closed.Status);
        Assert.Equal("Shelf changed.", closed.RejectionReason);
        Assert.False(closed.CompleteShelfReview(moderator, null, DateTime.UtcNow));
    }

    public class EventRecorder : DispatchProxy
    {
        public int Published { get; private set; }
        protected override object Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            Assert.IsType<ModerationDecisionChanged>(args![0]);
            Published++;
            return ValueTask.CompletedTask;
        }
    }
}
