using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shops.Application.Features.EditorialCollections;
using CoffeePeek.ShopsService.Filters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace CoffeePeek.ShopsService.Controllers;

[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[TypeFilter(typeof(EditorialCollectionExceptionFilter))]
public sealed class EditorialCollectionCoversController(IEditorialCollectionsStore collections, IEditorialCollectionCoverStore media) : ControllerBase
{
    [AllowAnonymous, HttpGet("api/v1/editorial-collections/{slug}/cover/{photoId:guid}")]
    public async Task<IActionResult> Public(string slug, Guid photoId, CancellationToken ct, [FromQuery] string variant = "card") =>
        await DownloadAsync(await collections.PublicCoverAsync(slug, photoId, variant, ct), ct);

    [Authorize(Policy = RoleConsts.Moderator), HttpGet("api/admin/editorial-collections/{id:guid}/cover/{photoId:guid}")]
    public async Task<IActionResult> Admin(Guid id, Guid photoId, CancellationToken ct, [FromQuery] string variant = "card") =>
        await DownloadAsync(await collections.AdminCoverAsync(id, photoId, variant, ct), ct);

    private async Task<IActionResult> DownloadAsync(EditorialCollectionCoverAccess? photo, CancellationToken ct)
    {
        if (photo == null) return NotFound();
        HttpResponseMessage response;
        try { response = await media.DownloadAsync(photo, ct); }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is (HttpRequestException or OperationCanceledException))
        { return StatusCode(503); }
        using var lease = response;
        if (!response.IsSuccessStatusCode)
            return StatusCode(response.StatusCode == System.Net.HttpStatusCode.NotFound ? 404 : 503);
        var type = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant();
        if (type is not ("image/jpeg" or "image/png" or "image/webp")) return StatusCode(503);
        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.ContentType = type;
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        await stream.CopyToAsync(Response.Body, ct);
        return new EmptyResult();
    }
}
