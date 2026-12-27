using CoffeePeek.Account.Domain.Entities.AccountDeletionRequestAggregate;
using CoffeePeek.Account.Persistence.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Account.Persistence.Repositories;

public class AccountDeletionRequestRepository(AccountDbContext dbContext) : IAccountDeletionRequestRepository
{
    private readonly DbSet<AccountDeletionRequest> _repository = dbContext.AccountDeletionRequests;

    public Task<AccountDeletionRequest?> GetActiveByUserId(Guid userId, CancellationToken ct = default) =>
        _repository.FirstOrDefaultAsync(
            x => x.UserId == userId &&
                 (x.Status == AccountDeletionRequestStatus.PendingConfirmation ||
                  x.Status == AccountDeletionRequestStatus.Processing),
            ct);

    public Task<AccountDeletionRequest?> GetByTokenHash(string tokenHash, CancellationToken ct = default) =>
        _repository.FirstOrDefaultAsync(
            x => x.ConfirmationTokenHash == tokenHash,
            ct);

    public async Task Add(AccountDeletionRequest request, CancellationToken ct = default) =>
        await _repository.AddAsync(request, ct);

    public Task Update(AccountDeletionRequest request, CancellationToken ct = default)
    {
        _repository.Update(request);
        return Task.CompletedTask;
    }

    public Task<AccountDeletionReceipt?> GetReceipt(string tokenHash, DateTime nowUtc, CancellationToken ct = default) =>
        dbContext.AccountDeletionReceipts.AsNoTracking()
            .FirstOrDefaultAsync(x => x.TokenHash == tokenHash && x.KeepUntilUtc > nowUtc, ct);

    public async Task AddReceipt(AccountDeletionReceipt receipt, DateTime nowUtc, CancellationToken ct = default)
    {
        await dbContext.AccountDeletionReceipts.Where(x => x.KeepUntilUtc <= nowUtc).ExecuteDeleteAsync(ct);
        dbContext.AccountDeletionReceipts.Add(receipt);
    }
}
