using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CoffeePeek.Contract.Dtos.CheckIns;
using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shared.Kernel.Exceptions;
using Microsoft.Extensions.Options;

namespace CoffeePeek.Moderation.Infrastructure.Shops;

public sealed class CurrentCheckInsClient(HttpClient client, IOptions<GatewayAuthOptions> auth) : ICurrentCheckInsClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task<CurrentCheckInsPage> GetPageAsync(CurrentCheckInsQuery query, CancellationToken ct)
    {
        var path = FormattableString.Invariant($"/internal/check-ins/current?page={query.Page}&pageSize={query.PageSize}");
        if (query.CurrentState is { } state) path += $"&currentState={state}";
        if (query.UserId is { } userId) path += $"&userId={userId}";
        if (query.Search is { } search) path += $"&search={Uri.EscapeDataString(search)}";

        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.AddGatewayAuthHeader(auth.Value.SecretKey);
        try
        {
            using var response = await client.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<CurrentCheckInsPage>(JsonOptions, ct)
                ?? throw new ServiceUnavailableException("Не удалось загрузить текущее состояние чекинов.");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            throw new ServiceUnavailableException("Не удалось загрузить текущее состояние чекинов.", ex);
        }
    }
}
