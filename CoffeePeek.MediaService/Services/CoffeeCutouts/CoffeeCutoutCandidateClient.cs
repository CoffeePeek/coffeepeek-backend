using System.Net.Http.Json;
using CoffeePeek.Contract.Dtos.Coffee;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using Microsoft.Extensions.Options;

namespace CoffeePeek.MediaService.Services.CoffeeCutouts;

public sealed class CoffeeCutoutCandidateClient(HttpClient http, IOptions<GatewayAuthOptions> auth) : ICoffeeCutoutCandidateSource
{
    public async Task<CoffeeCutoutCandidate[]> ReadAsync(Guid? afterPhotoId, int limit, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"internal/coffee-cutouts/candidates?limit={limit}" + (afterPhotoId.HasValue ? $"&afterPhotoId={afterPhotoId:D}" : ""));
        request.Headers.Add(GatewayHeaderConsts.XGatewayAuth, auth.Value.SecretKey);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await using var bounded = new CoffeeCutoutBuffer(2 * 1024 * 1024);
        await response.Content.CopyToAsync(bounded, ct);
        return System.Text.Json.JsonSerializer.Deserialize<CoffeeCutoutCandidate[]>(bounded.ToArray(),
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))
            ?? throw new InvalidDataException("Invalid coffee cutout inventory.");
    }
}
