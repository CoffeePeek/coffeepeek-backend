namespace CoffeePeek.Account.Domain.Entities.AccountDeletionRequestAggregate;

public interface IAccountDeletionRequestRepository
{
    Task<AccountDeletionRequest?> GetActiveByUserId(Guid userId, CancellationToken ct = default);
    Task<AccountDeletionRequest?> GetByTokenHash(string tokenHash, CancellationToken ct = default);
    Task Add(AccountDeletionRequest request, CancellationToken ct = default);
    Task Update(AccountDeletionRequest request, CancellationToken ct = default);
    Task<AccountDeletionReceipt?> GetReceipt(string tokenHash, DateTime nowUtc, CancellationToken ct = default);
    /// <summary>Saves the receipt with the current unit of work and removes the outdated ones.</summary>
    Task AddReceipt(AccountDeletionReceipt receipt, DateTime nowUtc, CancellationToken ct = default);
}
