using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Contract.Dtos.Avatars;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Response;
using Microsoft.Extensions.Options;

namespace CoffeePeek.Account.Infrastructure.Media;

public sealed class MediaAvatarUploadConfirmation(HttpClient client, IOptions<GatewayAuthOptions> auth) : IAvatarUploadConfirmation
{
    public async Task<ConfirmedAvatarDto> ConfirmAsync(Guid ownerId, string storageKey, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/internal/avatars/confirm")
        {
            Content = JsonContent.Create(new ConfirmAvatarUploadRequest(storageKey))
        };
        request.AddGatewayAuthHeader(auth.Value.SecretKey);
        request.Headers.TryAddWithoutValidation(GatewayHeaderConsts.XUserId, ownerId.ToString());
        try
        {
            using var response = await client.SendAsync(request, ct);
            if (response.StatusCode == HttpStatusCode.BadRequest)
                throw new ValidationException("Avatar upload was not found, complete or valid.", "INVALID_AVATAR_UPLOAD");
            if (response.StatusCode == HttpStatusCode.Conflict)
                throw new ConflictException("This avatar upload has been replaced.", "AVATAR_UPLOAD_REPLACED", 409);
            if (!response.IsSuccessStatusCode) throw Unavailable();
            var payload = await response.Content.ReadFromJsonAsync<Response<ConfirmedAvatarDto>>(cancellationToken: ct);
            if (payload is not { IsSuccess: true, Data: { } photo } || photo.PhotoId == Guid.Empty || photo.SizeBytes <= 0
                || string.IsNullOrWhiteSpace(photo.StorageKey) || string.IsNullOrWhiteSpace(photo.FileName)
                || string.IsNullOrWhiteSpace(photo.ContentType)) throw Unavailable();
            return photo;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or NotSupportedException
                                  || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw Unavailable();
        }
    }

    private static ServiceUnavailableException Unavailable() =>
        new("Media could not confirm the avatar upload.", "AVATAR_MEDIA_UNAVAILABLE");
}
