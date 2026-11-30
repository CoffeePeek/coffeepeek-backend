using CoffeePeek.Contract.Dtos.EditorialCollections;
using CoffeePeek.MediaService.Configuration;
using CoffeePeek.MediaService.Data;
using CoffeePeek.MediaService.Handlers;
using CoffeePeek.MediaService.Services;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CoffeePeek.MediaService.Controllers;

/// <summary>Shops-only access. Shops authorizes a saved draft or current public revision before proxying a variant.</summary>
[ApiController]
[Route("internal/editorial-collection-covers")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InternalEditorialCollectionCoversController(ClaimEditorialCollectionCoverHandler claims, MediaDbContext db,
    ICheckInPhotoReader reader, IUserContext user, IOptions<GatewayAuthOptions> authOptions) : ControllerBase
{
    private bool IsTrusted => GatewayAuthVerifier.IsTrusted(Request.Headers[GatewayHeaderConsts.XGatewayAuth], authOptions.Value.SecretKey);

    [HttpPost("claim")]
    public async Task<IActionResult> Claim([FromBody] ClaimEditorialCollectionCoverRequest request, CancellationToken ct)
    {
        if (!IsTrusted || user.GetUserId() is not { } actor) return Unauthorized();
        var response = await claims.ClaimAsync(request, actor, ct);
        return response.IsSuccess ? Ok(response) : StatusCode(response.StatusCode ?? 400, response);
    }

    [HttpGet("{collectionId:guid}/{photoId:guid}")]
    public async Task<IActionResult> Download(Guid collectionId, Guid photoId, CancellationToken ct, [FromQuery] string variant = "card")
    {
        if (!IsTrusted) return Unauthorized();
        var key = EditorialCoverStorageKey.Variant(photoId, variant);
        if (key == null) return NotFound();
        var photo = await db.Photos.AsNoTracking().SingleOrDefaultAsync(p => p.Id == photoId && p.OwnerId == collectionId
            && p.CollectionId == collectionId && p.OwnerType == OwnerType.EditorialCollection && p.BucketType == BucketType.CheckIn
            && p.CollectionCoverValidatedAtUtc != null && (p.Status == PhotoStatus.Pending || p.Status == PhotoStatus.Confirmed), ct);
        if (photo == null || photo.StorageKey != EditorialCoverStorageKey.Card(photoId)) return NotFound();
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.ContentType = variant == "source" ? photo.EditorialSourceContentType ?? "application/octet-stream" : "image/jpeg";
        await reader.CopyToAsync(key, Response.Body, ct);
        return new EmptyResult();
    }
}
