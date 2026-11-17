using CoffeePeek.Contract.Dtos.CheckIns;

namespace CoffeePeek.Moderation.Application.Abstractions;

public interface ICurrentCheckInsClient
{
    Task<CurrentCheckInsPage> GetPageAsync(CurrentCheckInsQuery query, CancellationToken ct);
}
