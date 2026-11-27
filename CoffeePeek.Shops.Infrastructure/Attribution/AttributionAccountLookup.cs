using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoffeePeek.Contract.Dtos.Attribution;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shops.Application.Features.Attribution;
using Microsoft.Extensions.Options;
namespace CoffeePeek.Shops.Infrastructure.Attribution;

public sealed class AttributionAccountLookup(IHttpClientFactory factory, IOptions<GatewayAuthOptions> auth) : IAttributionAccountLookup
{
    public async Task<AttributionAccountDto?> GetAsync(Guid userId, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/internal/attribution/accounts/{userId}");
        request.AddGatewayAuthHeader(auth.Value.SecretKey);
        try
        {
            using var response = await factory.CreateClient("attribution-account").SendAsync(request, ct);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return null;
            if (!response.IsSuccessStatusCode)
                throw new AttributionException("Account analytics setting is unavailable.", 503, "DEPENDENCY_UNAVAILABLE");
            var account = await response.Content.ReadFromJsonAsync<AttributionAccountDto>(cancellationToken: ct);
            if (account is null || account.UserId != userId)
                throw new AttributionException("Invalid account attribution response.", 503, "DEPENDENCY_UNAVAILABLE");
            return account;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new AttributionException("Account analytics setting is unavailable.", 503, "DEPENDENCY_UNAVAILABLE");
        }
    }
}
