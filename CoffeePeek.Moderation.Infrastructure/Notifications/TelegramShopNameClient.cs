using System.Net.Http.Json;
using System.Text.Json;
using CoffeePeek.Contract.Dtos.Internal;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Options;
using Microsoft.Extensions.Options;

namespace CoffeePeek.Moderation.Infrastructure.Notifications;

public sealed class TelegramShopNameClient(HttpClient client, IOptions<GatewayAuthOptions> auth)
{
    // Best-effort decoration only. Do not retry a delivered notification for a missing shop.
    public async Task<string?> FindAsync(Guid shopId, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/internal/shops/{shopId:D}/name");
        request.AddGatewayAuthHeader(auth.Value.SecretKey);
        try
        {
            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return null;
            var shop = await response.Content.ReadFromJsonAsync<ShopNameDto>(cancellationToken: ct);
            return shop?.Id == shopId ? shop.Name : null;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested &&
            ex is HttpRequestException or OperationCanceledException or JsonException or IOException)
        {
            return null;
        }
    }
}
