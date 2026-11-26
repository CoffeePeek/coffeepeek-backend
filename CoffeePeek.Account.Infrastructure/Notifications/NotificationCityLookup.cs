using CoffeePeek.Account.Application.Features.Notifications;
using CoffeePeek.Shared.Auth;

namespace CoffeePeek.Account.Infrastructure.Notifications;

public sealed class NotificationCityLookup(PublicAddressHttpClient client) : INotificationCityLookup
{
    public async Task<Guid?> ResolveAsync(string slug, CancellationToken ct) =>
        (await client.ResolveAsync("notification-target-shops", "cities", slug, ct))?.EntityId;
}
