using CoffeePeek.Contract.Events.Account;

namespace CoffeePeek.Shops.Application.Features.Discovery;

/// <summary>Account deletion removes the person's own favorites, drinks included. Idempotent.</summary>
public static class DeleteAccountFavoritesHandler
{
    public static Task Handle(AccountDeletionRequestedV1 message, IDiscoveryFavoritesStore favorites, CancellationToken ct) =>
        favorites.DeleteForOwnerAsync(message.UserId, ct);
}
