using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Infrastructure.Consumers;
using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Contract.Events.Moderation;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace CoffeePeek.Account.Infrastructure.Tests.Consumers;

public class ModerationShopApprovedAccountHandlerTests
{
    private static readonly ModerationShopApprovedEvent Message = new(Guid.NewGuid(),
        new ShopDto { Id = Guid.NewGuid(), Name = "Cafe", Photos = [], CheckIns = [] });

    [Fact]
    public async Task Handle_CreditsTheAuthorByShopIdAndForwardsCancellation()
    {
        using var cts = new CancellationTokenSource();
        var store = new Mock<IUserContributionStore>(MockBehavior.Strict);
        store.Setup(s => s.CreditAsync(UserContributionKind.ApprovedShop, Message.UserId!.Value, Message.Shop.Id, cts.Token))
            .ReturnsAsync(true);

        await Handler(store.Object).Handle(Message, cts.Token);

        store.VerifyAll();
    }

    [Fact]
    public async Task Handle_IgnoresAnonymousShopsAndFailsForMissingAuthor()
    {
        var ct = TestContext.Current.CancellationToken;
        await Handler(new Mock<IUserContributionStore>(MockBehavior.Strict).Object).Handle(Message with { UserId = null }, ct);

        var act = () => Handler(Mock.Of<IUserContributionStore>()).Handle(Message, ct);
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    private static ModerationShopApprovedAccountHandler Handler(IUserContributionStore store) =>
        new(store, NullLogger<ModerationShopApprovedAccountHandler>.Instance);
}
