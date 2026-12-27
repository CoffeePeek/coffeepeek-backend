namespace CoffeePeek.Account.Domain.Entities.AccountDeletionRequestAggregate;

/// <summary>
/// Outlives the deleted user and request for a day, so repeating a confirmation whose answer was lost succeeds again.
/// Holds no profile data and no user id.
/// </summary>
public sealed class AccountDeletionReceipt
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(1);

    public string TokenHash { get; private set; } = null!;
    public Guid RequestId { get; private set; }
    public DateTime RequestExpiresAtUtc { get; private set; }
    public DateTime ResendAvailableAtUtc { get; private set; }
    public DateTime KeepUntilUtc { get; private set; }

    // ReSharper disable once UnusedMember.Local
    private AccountDeletionReceipt() { }

    public AccountDeletionReceipt(AccountDeletionRequest request, DateTime nowUtc)
    {
        TokenHash = request.ConfirmationTokenHash;
        RequestId = request.Id;
        RequestExpiresAtUtc = request.ExpiresAtUtc;
        ResendAvailableAtUtc = request.ResendAvailableAtUtc;
        KeepUntilUtc = nowUtc.Add(Lifetime);
    }
}
