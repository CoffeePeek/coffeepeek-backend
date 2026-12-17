using System.Net.Http.Json;
using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Options;
using Microsoft.Extensions.Options;

namespace CoffeePeek.Moderation.Infrastructure.Shops;

public sealed class OwnerEditorialShopPreflight(IHttpClientFactory clients, IOptions<GatewayAuthOptions> options)
    : IOwnerEditorialShopPreflight
{
    public async Task<int> ValidateAsync(Guid shopId, Guid ownerId, OwnerEditorialShopChange change, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"/internal/owner-editorial-shop-changes/{shopId}/validate?ownerId={ownerId}")
        {
            Content = JsonContent.Create(change)
        };
        request.AddGatewayAuthHeader(options.Value.SecretKey);
        try
        {
            using var response = await clients.CreateClient("shops-roaster-lookup").SendAsync(request, ct);
            return (int)response.StatusCode switch { 204 => 204, 400 => 400, 404 => 404, 409 => 409, _ => 503 };
        }
        catch (Exception ex) when (!ct.IsCancellationRequested &&
            ex is HttpRequestException or OperationCanceledException or Polly.ExecutionRejectedException)
        {
            return 503;
        }
    }
}
