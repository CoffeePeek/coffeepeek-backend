using CoffeePeek.Contract.Events.Account;
namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>Participates in the same confirmed account-deletion workflow as saved collections.</summary>
public static class DeleteAccountAttributionHandler
{
    public static Task Handle(AccountDeletionRequestedV1 message, IAttributionPrivacyStore attribution, CancellationToken ct) => attribution.DeleteAccountAsync(message.UserId, ct);
}
