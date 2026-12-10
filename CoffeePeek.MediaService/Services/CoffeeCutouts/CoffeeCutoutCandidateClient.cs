using System.Net.Http.Json;
using CoffeePeek.Contract.Dtos.Coffee;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using Microsoft.Extensions.Options;

namespace CoffeePeek.MediaService.Services.CoffeeCutouts;

public sealed class CoffeeCutoutCandidateClient(HttpClient http, IOptions<GatewayAuthOptions> auth) : ICoffeeCutoutCandidateSource
{
    private static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(20);

    public async Task<CoffeeCutoutCandidate[]> ReadAsync(Guid? afterPhotoId, int limit, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"internal/coffee-cutouts/candidates?limit={limit}" + (afterPhotoId.HasValue ? $"&afterPhotoId={afterPhotoId:D}" : ""));
        request.Headers.Add(GatewayHeaderConsts.XGatewayAuth, auth.Value.SecretKey);
        var deadline = http.Timeout > TimeSpan.Zero && http.Timeout != Timeout.InfiniteTimeSpan
            ? http.Timeout
            : DefaultRequestTimeout;
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(deadline);
        var requestCt = timeoutCts.Token;
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, requestCt);
        response.EnsureSuccessStatusCode();
        await using var bounded = new CoffeeCutoutBuffer(2 * 1024 * 1024);
        await response.Content.CopyToAsync(bounded, requestCt);
        return System.Text.Json.JsonSerializer.Deserialize<CoffeeCutoutCandidate[]>(bounded.ToArray(),
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))
            ?? throw new InvalidDataException("Invalid coffee cutout inventory.");
    }
}
