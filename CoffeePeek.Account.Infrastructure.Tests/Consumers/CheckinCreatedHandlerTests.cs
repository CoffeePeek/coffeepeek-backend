using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Infrastructure.Consumers;
using CoffeePeek.Contract.Events.Shops;
using FluentAssertions;
using Moq;

namespace CoffeePeek.Account.Infrastructure.Tests.Consumers;

public class CheckinCreatedHandlerTests
{
    private static readonly CheckinCreatedEvent Message = new()
    {
        UserId = Guid.NewGuid(), ShopId = Guid.NewGuid(), CheckInId = Guid.NewGuid(), CreatedAt = DateTime.UtcNow
    };

    [Fact]
    public async Task Handle_CreditsTheAuthorByCheckInId()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new Mock<IUserContributionStore>(MockBehavior.Strict);
        store.Setup(s => s.CreditAsync(UserContributionKind.CheckIn, Message.UserId, Message.CheckInId, ct)).ReturnsAsync(true);

        await new CheckinCreatedHandler(store.Object).Handle(Message, ct);

        store.VerifyAll();
    }

    [Fact]
    public async Task Handle_MissingAuthorFails()
    {
        var act = () => new CheckinCreatedHandler(Mock.Of<IUserContributionStore>())
            .Handle(Message, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }
}
