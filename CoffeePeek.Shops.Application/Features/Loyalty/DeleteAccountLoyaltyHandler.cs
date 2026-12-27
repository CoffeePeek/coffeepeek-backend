using CoffeePeek.Contract.Events.Account;

namespace CoffeePeek.Shops.Application.Features.Loyalty;

/// <summary>Participates in the same confirmed account-deletion workflow as saved collections.</summary>
public static class DeleteAccountLoyaltyHandler
{
    public static Task Handle(AccountDeletionRequestedV1 message, ILoyaltyPrivacyStore loyalty, CancellationToken ct) =>
        loyalty.ForgetPersonAsync(message.UserId, ct);
}
