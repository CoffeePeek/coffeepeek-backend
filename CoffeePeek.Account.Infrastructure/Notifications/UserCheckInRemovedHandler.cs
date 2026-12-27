using CoffeePeek.Account.Application.Features.Notifications;
using CoffeePeek.Contract.Events.Shops;

namespace CoffeePeek.Account.Infrastructure.Notifications;

public sealed class UserCheckInRemovedHandler(IPushNotificationStore store)
{
    public Task Handle(UserCheckInRemoved message, CancellationToken ct) => store.RecalculateStreakAsync(message.UserId, ct);
}
