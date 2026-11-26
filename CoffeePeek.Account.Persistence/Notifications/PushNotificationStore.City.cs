using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Account.Persistence.Notifications;

public sealed partial class PushNotificationStore
{
    public Task SetCityAsync(Guid userId, Guid? cityId, CancellationToken ct) => LockedAsync(userId, async () =>
    {
        if (cityId == Guid.Empty) throw new ValidationException("A valid city identity is required.");
        await EnsureUserAsync(userId, ct);
        (await PreferencesAsync(userId, ct)).CityId = cityId;
        await db.SaveChangesAsync(ct);
    }, ct);
}
