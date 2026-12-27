using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Contract.Events.Shops;

namespace CoffeePeek.Account.Infrastructure.Consumers;

public class CheckinCreatedHandler(IUserContributionStore contributions)
{
    public async Task Handle(CheckinCreatedEvent message, CancellationToken ct)
    {
        if (!await contributions.CreditAsync(UserContributionKind.CheckIn, message.UserId, message.CheckInId, ct))
            throw new InvalidOperationException($"User {message.UserId} not found for check-in event");
    }
}
