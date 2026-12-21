using System.Net.Http.Json;
using CoffeePeek.Account.Application.Features.Notifications;
using CoffeePeek.Contract.Dtos.CheckIns;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shared.Kernel.Time;
using Microsoft.Extensions.Options;

namespace CoffeePeek.Account.Infrastructure.Notifications;

public sealed class StreakSnapshotClient(IHttpClientFactory clients, IOptions<GatewayAuthOptions> auth) : IStreakSnapshotClient
{
    public async Task<CheckInStreakDto> ReadAsync(Guid userId, string timeZone, CancellationToken ct)
    {
        _ = CalendarClock.Zone(timeZone);
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"internal/check-ins/streak?userId={userId:D}&timeZone={Uri.EscapeDataString(timeZone)}");
        request.Headers.TryAddWithoutValidation(GatewayHeaderConsts.XGatewayAuth, auth.Value.SecretKey);
        using var response = await clients.CreateClient("notification-target-shops").SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<CheckInStreakDto>(cancellationToken: ct)
            ?? throw new InvalidOperationException("Missing check-in streak.");
    }
}
