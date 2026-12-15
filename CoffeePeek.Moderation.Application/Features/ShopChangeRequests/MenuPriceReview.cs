using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Contract.Dtos.Menu;
using CoffeePeek.Contract.Enums;
using ShopChangeRequest = CoffeePeek.Moderation.Domain.Aggregates.ShopChangeRequestAggregate.ShopChangeRequest;
using DomainSection = CoffeePeek.Moderation.Domain.Aggregates.ShopChangeRequestAggregate.ShopChangeSection;

namespace CoffeePeek.Moderation.Application.Features.ShopChangeRequests;

internal static class MenuPriceReview
{
    private const string HistoryKey = "menuCorrections";

    // Protect the interval between viewing and deciding, in addition to xmin at commit.
    // Use typed JSON so PostgreSQL jsonb key ordering does not affect the token.
    internal static string Token(ShopChangeRequest request)
    {
        var proposal = ShopChangeRequestPayload.Deserialize(request.PayloadJson);
        return Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { request.Id, request.ShopId, proposal }, JsonSerializerOptions.Web)));
    }

    internal static MenuPriceCorrectionDto[]? ReadCorrections(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.TryGetProperty(HistoryKey, out var changes)
            ? changes.Deserialize<MenuPriceCorrectionDto[]>(JsonSerializerOptions.Web) : null;
    }

    internal static (ShopChangePayloadDto Payload, string Summary) Apply(
        ShopChangeRequest request, MenuPriceEdit[] prices, IReadOnlyList<CoffeeDrinkDefinitionDto> drinks)
    {
        var original = ShopChangeRequestPayload.Deserialize(request.PayloadJson);
        if (original.Menu is not { Items: { } items } menu || prices is not { Length: > 0 } || prices.Length > items.Count)
            throw new ArgumentException("Supply changed prices for proposed menu drinks.");

        var changes = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var edit in prices)
        {
            if (edit is null || string.IsNullOrWhiteSpace(edit.Slug) ||
                decimal.Round(edit.Price, 2) != edit.Price || !changes.TryAdd(edit.Slug, edit.Price))
                throw new ArgumentException("Supply unique drink slugs and prices with at most two decimal places.");
        }

        var history = new List<MenuPriceCorrectionDto>();
        var corrected = items.Select(item =>
        {
            if (!changes.Remove(item.Slug, out var price)) return item;
            if (item.Availability != MenuItemAvailability.Present || item.Price is not { } previous || previous == price)
                throw new ArgumentException("Only a present drink with a different price can be corrected.");
            history.Add(new(item.Slug, previous, price));
            return item with { Price = price };
        }).ToArray();
        if (changes.Count != 0) throw new ArgumentException("A drink was not part of this proposal.");

        // Validate the full outbound proposal against the live catalog and shared menu rules.
        var payload = original with { Menu = menu with { Items = corrected } };
        ShopChangeRequestPayload.Serialize(ShopChangeSection.Menu, payload, drinks);

        // Only server-generated deltas are appended to the stored proposal. They aren't part of
        // ShopChangePayloadDto, so clients cannot supply them and they never travel to Shops.
        var stored = JsonNode.Parse(request.PayloadJson)!.AsObject();
        stored[HistoryKey] = JsonSerializer.SerializeToNode(history, JsonSerializerOptions.Web);
        request.Edit(DomainSection.Menu, stored.ToJsonString());
        return (payload, $"Corrected menu prices: {history.Count}.");
    }
}
