using CoffeePeek.Contract.Dtos.EditorialCollections;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.EditorialCollections;
using CoffeePeek.ShopsService.Filters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace CoffeePeek.ShopsService.Controllers;

[ApiController, AllowAnonymous, Route("api/v1/editorial-collections")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[TypeFilter(typeof(EditorialCollectionExceptionFilter))]
public sealed class EditorialCollectionsController(IEditorialCollectionsStore collections) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? citySlug, [FromQuery] string? cursor, CancellationToken ct,
        [FromQuery] bool includeGlobal = true, [FromQuery] int limit = 2, [FromQuery] string locale = "ru") =>
        Ok(Response<EditorialCollectionPage>.Success(await collections.ListPublicAsync(citySlug, includeGlobal, cursor, limit, locale, ct)));

    [HttpGet("{slug}")]
    public async Task<IActionResult> Get(string slug, CancellationToken ct, [FromQuery] int limit = 20, [FromQuery] string locale = "ru")
    {
        var row = await collections.GetPublicAsync(slug, limit, locale, ct);
        return row == null ? NotFound() : Ok(Response<EditorialCollectionPublicDetail>.Success(row));
    }

    [HttpGet("{slug}/items")]
    public async Task<IActionResult> Items(string slug, [FromQuery] string? cursor, CancellationToken ct,
        [FromQuery] int limit = 20, [FromQuery] string locale = "ru")
    {
        var row = await collections.PublicItemsAsync(slug, cursor, limit, locale, ct);
        return row == null ? NotFound() : Ok(Response<EditorialCollectionPublicItemsPage>.Success(row));
    }
}
