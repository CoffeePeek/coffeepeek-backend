using CoffeePeek.Contract.Dtos.CheckIns;

namespace CoffeePeek.Shops.Application.Features.CheckIn;

public interface ICurrentCheckInsReader
{
    Task<CurrentCheckInsPage> GetPageAsync(CurrentCheckInsQuery query, CancellationToken ct);
}
