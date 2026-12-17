using System.Net;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Options;
using Microsoft.Extensions.Options;

namespace CoffeePeek.MediaService.Services;

public sealed class EditorialCoverReferenceLookup(HttpClient client, IOptions<GatewayAuthOptions> auth) : IEditorialCoverReferenceLookup
{
    public async Task<bool?> IsReferencedAsync(Guid collectionId, Guid photoId, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/internal/editorial-collection-covers/{collectionId}/{photoId}");
        request.AddGatewayAuthHeader(auth.Value.SecretKey);
        try
        {
            using var response = await client.SendAsync(request, ct);
            return response.StatusCode switch { HttpStatusCode.NoContent => true, HttpStatusCode.NotFound => false, _ => null };
        }
        catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException && !ct.IsCancellationRequested)
        { return null; }
    }
}
