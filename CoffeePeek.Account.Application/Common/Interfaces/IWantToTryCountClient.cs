namespace CoffeePeek.Account.Application.Common.Interfaces;

public interface IWantToTryCountClient
{
    Task<int> ReadAsync(Guid userId, CancellationToken ct);
}
