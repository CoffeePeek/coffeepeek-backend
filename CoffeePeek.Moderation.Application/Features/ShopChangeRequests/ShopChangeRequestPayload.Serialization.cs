using System.Text.Json;
using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Contract.Enums;
using CoffeePeek.Moderation.Application.Abstractions;

namespace CoffeePeek.Moderation.Application.Features.ShopChangeRequests;

public static partial class ShopChangeRequestPayload
{
    public static async Task<string> SerializeValidatedAsync(ShopChangeSection section,
        ShopChangePayloadDto payload, IActiveMenuDrinkCatalog catalog, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(payload);
        Validate(section, payload);
        if (section == ShopChangeSection.Menu && payload.Menu!.Items.Count > 0)
        {
            var active = await catalog.GetActiveSlugsAsync(ct);
            var slugs = active.ToDictionary(slug => slug, StringComparer.OrdinalIgnoreCase);
            var menu = payload.Menu;
            payload = payload with { Menu = menu with { Items = menu.Items.Select(item =>
                item with { Slug = CanonicalSlug(item.Slug, slugs) }).ToArray() } };
            Validate(section, payload);
        }
        return JsonSerializer.Serialize(payload, JsonOptions);
    }

    private static string CanonicalSlug(string slug, IReadOnlyDictionary<string, string> active) =>
        active.TryGetValue(slug.Trim(), out var canonical) ? canonical
            : throw new ArgumentException($"Coffee drink '{slug}' was not found in the active menu catalog.");
}
