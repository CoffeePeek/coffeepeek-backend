using System.Net.Http.Json;
using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Options;
using Microsoft.Extensions.Options;

namespace CoffeePeek.Moderation.Infrastructure.Shops;

public sealed class ShopShelfPreflight(IHttpClientFactory clients, IOptions<GatewayAuthOptions> options) : IShopShelfPreflight
{
    public async Task<int> ValidateAsync(Guid shopId, string slug, ShopCoffeeShelfChange change, CancellationToken ct)
    {
        var client = clients.CreateClient("shops-roaster-lookup");
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"/internal/shop-coffee-shelves/{shopId}/validate?slug={Uri.EscapeDataString(slug)}")
        {
            Content = JsonContent.Create(change)
        };
        request.AddGatewayAuthHeader(options.Value.SecretKey);
        try
        {
            using var response = await client.SendAsync(request, ct);
            return (int)response.StatusCode switch { 204 => 204, 400 => 400, 404 => 404, 409 => 409, _ => 503 };
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is
            HttpRequestException or OperationCanceledException or Polly.ExecutionRejectedException)
        {
            return 503;
        }
    }
}
