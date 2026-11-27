namespace CoffeePeek.Moderation.Application.Abstractions;

/// <summary>The current active menu drink slugs owned by the Shops service.</summary>
public interface IActiveMenuDrinkCatalog
{
    Task<IReadOnlyList<string>> GetActiveSlugsAsync(CancellationToken ct);
}
