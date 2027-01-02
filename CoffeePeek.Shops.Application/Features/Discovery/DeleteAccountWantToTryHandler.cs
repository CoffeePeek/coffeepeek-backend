using CoffeePeek.Contract.Events.Account;

namespace CoffeePeek.Shops.Application.Features.Discovery;

/// <summary>Account deletion removes the person's want-to-try list. Idempotent.</summary>
public static class DeleteAccountWantToTryHandler
{
    public static Task Handle(AccountDeletionRequestedV1 message, IWantToTryStore wantToTry, CancellationToken ct) =>
        wantToTry.DeleteForOwnerAsync(message.UserId, ct);
}
