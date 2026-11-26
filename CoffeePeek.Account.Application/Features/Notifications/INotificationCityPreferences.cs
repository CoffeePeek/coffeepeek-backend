namespace CoffeePeek.Account.Application.Features.Notifications;

public interface INotificationCityPreferences
{
    Task SetAsync(Guid userId, string? citySlug, CancellationToken ct);
}
