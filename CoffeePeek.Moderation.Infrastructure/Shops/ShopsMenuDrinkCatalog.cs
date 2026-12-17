using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CoffeePeek.Contract.Dtos.Menu;
using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shared.Kernel.Exceptions;
using Microsoft.Extensions.Options;

namespace CoffeePeek.Moderation.Infrastructure.Shops;

public sealed class ShopsMenuDrinkCatalog(IHttpClientFactory clients, IOptions<GatewayAuthOptions> auth)
    : IMenuDrinkCatalog
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task<CoffeeDrinkDefinitionDto[]> GetActiveAsync(CancellationToken ct)
    {
        try
        {
            using var client = clients.CreateClient("shops-menu-catalog");
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/menu/drinks");
            request.AddGatewayAuthHeader(auth.Value.SecretKey);
            using var response = await client.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            using var body = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: ct);
            if (body?.RootElement is not { ValueKind: JsonValueKind.Object } root ||
                !root.TryGetProperty("isSuccess", out var success) || success.ValueKind != JsonValueKind.True ||
                !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object ||
                !data.TryGetProperty("drinks", out var drinks) || drinks.ValueKind != JsonValueKind.Array)
                throw new JsonException("Invalid menu catalog response.");
            return drinks.Deserialize<CoffeeDrinkDefinitionDto[]>(JsonOptions)
                ?? throw new JsonException("Missing menu catalog.");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested &&
            ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            throw new ServiceUnavailableException("The menu drink catalog is temporarily unavailable.", ex);
        }
    }
}
