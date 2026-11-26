using CoffeePeek.Shared.Domain.PublicAddresses;
using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Account.Application.Features.Notifications;

/// <summary>Sets only the new-shop audience, independently of notification permission and push preferences.</summary>
public sealed class NotificationCityPreferences(IPushNotificationStore store, INotificationCityLookup cities)
    : INotificationCityPreferences
{
    public async Task SetAsync(Guid userId, string? citySlug, CancellationToken ct)
    {
        Guid? cityId = null;
        if (citySlug is not null)
        {
            if (!PublicSlug.IsValid(citySlug)) throw new ValidationException("Supply a valid public city slug or null.");
            cityId = await cities.ResolveAsync(citySlug, ct)
                ?? throw new NotFoundException("City not found.");
        }
        await store.SetCityAsync(userId, cityId, ct);
    }
}
