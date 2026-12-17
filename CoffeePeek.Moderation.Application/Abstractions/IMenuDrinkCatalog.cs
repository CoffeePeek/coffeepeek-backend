using CoffeePeek.Contract.Dtos.Menu;

namespace CoffeePeek.Moderation.Application.Abstractions;

public interface IMenuDrinkCatalog
{
    Task<CoffeeDrinkDefinitionDto[]> GetActiveAsync(CancellationToken ct);
}
