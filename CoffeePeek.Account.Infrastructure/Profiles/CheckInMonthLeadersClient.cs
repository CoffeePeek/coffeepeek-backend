using System.Net.Http.Json;
using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Contract.Dtos.CheckIns;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using Microsoft.Extensions.Options;

namespace CoffeePeek.Account.Infrastructure.Profiles;

public sealed class CheckInMonthLeadersClient(IHttpClientFactory clients, IOptions<GatewayAuthOptions> auth) : ICheckInMonthLeadersClient
{
    public async Task<CheckInMonthLeadersDto> ReadAsync(Guid userId, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"internal/check-ins/month-leaders?userId={userId:D}");
        request.Headers.TryAddWithoutValidation(GatewayHeaderConsts.XGatewayAuth, auth.Value.SecretKey);
        using var response = await clients.CreateClient("notification-target-shops").SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<CheckInMonthLeadersDto>(ct)
            ?? throw new System.Text.Json.JsonException("Missing check-in month leaders.");
    }
}
