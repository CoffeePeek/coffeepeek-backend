using System.Net.Http.Json;
using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.Shared.Kernel.Response;

namespace CoffeePeek.Moderation.Infrastructure.Shops;

public sealed class ShopsActiveMenuDrinkCatalog(IHttpClientFactory clients) : IActiveMenuDrinkCatalog
{
    public async Task<IReadOnlyList<string>> GetActiveSlugsAsync(CancellationToken ct)
    {
        // Share the existing bounded Shops lookup client, including its service-discovery address.
        var client = clients.CreateClient("shops-roaster-lookup");
        using var response = await client.GetAsync("/api/menu/drinks", ct);
        response.EnsureSuccessStatusCode();
        var envelope = await response.Content.ReadFromJsonAsync<Response<CatalogData>>(cancellationToken: ct);
        if (envelope is not { IsSuccess: true, Data.Drinks: { } drinks }
            || drinks.Any(drink => drink is null || string.IsNullOrWhiteSpace(drink.Slug)))
            throw new HttpRequestException("The active menu drink catalog could not be read.");
        return drinks.Select(drink => drink.Slug!).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private sealed record CatalogData(CatalogDrink[]? Drinks);
    private sealed record CatalogDrink(string? Slug);
}
