namespace CoffeePeek.Account.Application.Features.Notifications;

/// <summary>Resolves the public city identity owned by Shops without sharing its persistence model.</summary>
public interface INotificationCityLookup
{
    Task<Guid?> ResolveAsync(string slug, CancellationToken ct);
}
