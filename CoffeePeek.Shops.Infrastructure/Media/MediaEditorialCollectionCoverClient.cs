using System.Net;
using System.Net.Http.Json;
using CoffeePeek.Contract.Dtos.EditorialCollections;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.EditorialCollections;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoffeePeek.Shops.Infrastructure.Media;

public sealed class MediaEditorialCollectionCoverClient(IHttpClientFactory clients, IOptions<GatewayAuthOptions> auth,
    ILogger<MediaEditorialCollectionCoverClient> logger) : IEditorialCollectionCoverStore
{
    public async Task<EditorialCollectionCover> ClaimAsync(Guid actorId, Guid collectionId, string storageKey, CancellationToken ct)
    {
        using var request = Request(HttpMethod.Post, "/internal/editorial-collection-covers/claim", actorId);
        request.Content = JsonContent.Create(new ClaimEditorialCollectionCoverRequest(collectionId, storageKey));
        try
        {
            using var response = await clients.CreateClient(MediaUploadedPhotoLookup.HttpClientName).SendAsync(request, ct);
            if ((int)response.StatusCode >= 500 || response.StatusCode == HttpStatusCode.Unauthorized) throw Unavailable();
            if (!response.IsSuccessStatusCode)
                throw new EditorialCollectionException("Cover upload was not found, owned or valid.", 400, "EDITORIAL_COVER_INVALID");
            var payload = await response.Content.ReadFromJsonAsync<Response<ClaimedEditorialCollectionCoverDto>>(cancellationToken: ct);
            if (payload is not { IsSuccess: true, Data: { } photo } || photo.PhotoId == Guid.Empty
                || photo.SizeBytes is <= 0 or > 1048576 || photo.ContentType != "image/jpeg"
                || photo.StorageKey != $"editorial-covers/sealed/{photo.PhotoId:N}/card.jpg") throw Unavailable();
            return new(photo.PhotoId, photo.StorageKey, photo.ContentType, photo.SizeBytes);
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException
                                      || ex is TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Editorial cover claim failed for {CollectionId}", collectionId);
            throw Unavailable();
        }
    }

    public async Task<HttpResponseMessage> DownloadAsync(EditorialCollectionCoverAccess access, CancellationToken ct)
    {
        if (access.Variant is not ("source" or "card" or "thumbnail"))
            throw new EditorialCollectionException("Cover variant was not found.", 404, "EDITORIAL_COVER_NOT_FOUND");
        using var request = Request(HttpMethod.Get,
            $"/internal/editorial-collection-covers/{access.CollectionId}/{access.PhotoId}?variant={access.Variant}");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var response = await clients.CreateClient(MediaUploadedPhotoLookup.HttpClientName)
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        try
        {
            await response.Content.LoadIntoBufferAsync(1048576, timeout.Token);
            return response;
        }
        catch { response.Dispose(); throw; }
    }

    private HttpRequestMessage Request(HttpMethod method, string path, Guid? actor = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.AddGatewayAuthHeader(auth.Value.SecretKey);
        if (actor != null) request.Headers.TryAddWithoutValidation(GatewayHeaderConsts.XUserId, actor.ToString());
        return request;
    }

    private static EditorialCollectionException Unavailable() =>
        new("Cover storage is unavailable; retry the same upload.", 503, "EDITORIAL_COVER_UNAVAILABLE");
}
