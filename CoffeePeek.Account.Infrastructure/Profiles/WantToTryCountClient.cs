using System.Net.Http.Json;
using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using Microsoft.Extensions.Options;

namespace CoffeePeek.Account.Infrastructure.Profiles;

public sealed class WantToTryCountClient(IHttpClientFactory clients, IOptions<GatewayAuthOptions> auth) : IWantToTryCountClient
{
    public async Task<int> ReadAsync(Guid userId, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"internal/want-to-try/count?userId={userId:D}");
        request.Headers.TryAddWithoutValidation(GatewayHeaderConsts.XGatewayAuth, auth.Value.SecretKey);
        using var response = await clients.CreateClient("notification-target-shops").SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<int>(ct);
    }
}
