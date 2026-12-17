using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Contract.Enums;
using CoffeePeek.Contract.Events.Moderation;
using CoffeePeek.Moderation.Application.Features.ShopChangeRequests;
using CoffeePeek.Moderation.Domain.Aggregates;
using CoffeePeek.Moderation.Domain.Aggregates.ShopChangeRequestAggregate;
using CoffeePeek.Shared.Kernel;
using Moq;
using Wolverine;
using Section = CoffeePeek.Contract.Enums.ShopChangeSection;
using DomainSection = CoffeePeek.Moderation.Domain.Aggregates.ShopChangeRequestAggregate.ShopChangeSection;

namespace CoffeePeek.Moderation.Application.Tests.Features;

public sealed class ShopShelfDecisionTests
{
    private static readonly ShopCoffeeShelfChange Change = new(new string('f', 64), [new("guji", 250, true)]);
    private static readonly ShopChangePayloadDto Payload = new(CoffeeShelf: Change);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DecisionOnlyReservesOneReviewer_UntilAnAuthoritativeOutcome(bool applied)
    {
        var request = ShopChangeRequest.Create(Guid.NewGuid(), Guid.NewGuid(), DomainSection.CoffeeShelf,
            ShopChangeRequestPayload.Serialize(Section.CoffeeShelf, Payload));
        var repo = new Mock<IShopChangeRequestRepository>();
        var ct = TestContext.Current.CancellationToken;
        repo.Setup(x => x.GetByIdAsync(request.Id, ct)).ReturnsAsync(request);
        var audit = Mock.Of<IModerationAuditLogRepository>();
        var bus = new Mock<IMessageBus>(MockBehavior.Strict);
        var user = Guid.NewGuid();
        var decision = new DecideShopChangeRequestCommand(request.Id, ModerationStatus.Approved, null, user);
        var foreign = decision with { ModeratorUserId = request.SubmittedByUserId };
        Assert.Equal(403, (await DecideShopChangeRequestHandler.Handle(foreign, repo.Object, audit, bus.Object, ct)).Item1.StatusCode);
        var (response, outbound) = await DecideShopChangeRequestHandler.Handle(decision, repo.Object, audit, bus.Object, ct);
        var command = Assert.IsType<ApplyShopCoffeeShelfChangeV1>(outbound);
        Assert.Equal(202, response.StatusCode);
        Assert.Equal(user, command.ReviewerId);
        Assert.Equal(request.ShopId, command.ShopId);
        Assert.Equal(Change.Items, command.Change.Items);
        var pending = ShopChangeRequestPayload.Map(request);
        Assert.Equal(ModerationStatus.Pending, pending.Status);
        Assert.True(pending.IsApplying);
        Assert.Equal(409, (await DecideShopChangeRequestHandler.Handle(decision, repo.Object, audit, bus.Object, ct)).Item1.StatusCode);
        Assert.Equal(409, (await DecideShopChangeRequestHandler.Handle(decision with { Status = ModerationStatus.Rejected },
            repo.Object, audit, bus.Object, ct)).Item1.StatusCode);
        Assert.Equal(409, (await UpdateShopChangeRequestHandler.Handle(new(request.Id, Section.Description,
            new(Description: "changed"), user), repo.Object, Mock.Of<IUnitOfWork>(), Mock.Of<IMenuDrinkCatalog>(), ct)).StatusCode);
        Assert.False(request.CompleteShelfReview(Guid.NewGuid(), null, DateTime.UtcNow));
        var reason = applied ? null : "Shelf changed; please reload.";
        Assert.True(request.CompleteShelfReview(user, reason, DateTime.UtcNow));
        Assert.False(request.CompleteShelfReview(user, null, DateTime.UtcNow));
        var final = ShopChangeRequestPayload.Map(request);
        Assert.Equal(applied ? ModerationStatus.Approved : ModerationStatus.Rejected, final.Status);
        Assert.Equal(reason, final.RejectionReason);
        Assert.False(final.IsApplying);
        bus.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task RejectionRequiresReasonAndDoesNotSendAnApplyCommand()
    {
        var request = ShopChangeRequest.Create(Guid.NewGuid(), Guid.NewGuid(), DomainSection.CoffeeShelf,
            ShopChangeRequestPayload.Serialize(Section.CoffeeShelf, Payload));
        var repo = new Mock<IShopChangeRequestRepository>();
        var ct = TestContext.Current.CancellationToken;
        repo.Setup(x => x.GetByIdAsync(request.Id, ct)).ReturnsAsync(request);
        var decision = new DecideShopChangeRequestCommand(request.Id, ModerationStatus.Rejected, "Unavailable", Guid.NewGuid());
        var (response, outbound) = await DecideShopChangeRequestHandler.Handle(decision, repo.Object,
            Mock.Of<IModerationAuditLogRepository>(), Mock.Of<IMessageBus>(), ct);
        Assert.True(response.IsSuccess);
        Assert.Null(outbound);
        Assert.Equal(ModerationStatus.Rejected, ShopChangeRequestPayload.Map(request).Status);
        Assert.Equal("Unavailable", request.RejectionReason);
    }

    [Fact]
    public void AmbiguousOrMalformedPayloadNeverEntersModeration()
    {
        void Invalid(ShopChangePayloadDto payload) =>
            Assert.Throws<ArgumentException>(() => ShopChangeRequestPayload.Serialize(Section.CoffeeShelf, payload));
        Invalid(new());
        Invalid(Payload with { Description = "other" });
        Invalid(new(CoffeeShelf: Change with { ShelfVersion = "1" }));
        Invalid(new(CoffeeShelf: Change with { Items = [] }));
        Invalid(new(CoffeeShelf: Change with { Items = [Change.Items[0], Change.Items[0]] }));
        Invalid(new(CoffeeShelf: Change with { Items = [new("guji", 0, true)] }));
        Assert.Throws<ArgumentException>(() => ShopChangeRequestPayload.Serialize(Section.Description, Payload));
    }
}
