using CoffeePeek.Shared.Kernel.Response;
using Microsoft.AspNetCore.Mvc;
using CoffeePeek.Contract.Dtos.PublicAddresses;
using CoffeePeek.Shops.Application.PublicAddresses;

namespace CoffeePeek.ShopsService.Controllers;

/// <summary>Public roaster profile — address, contact, photos, about, and the shops carrying it.</summary>
[ApiController]
[Route("api/roasters")]
[ProducesErrorResponseType(typeof(ErrorResponse))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class RoastersController(PublicDiscoveryService discovery, CoffeePeek.Shops.Application.Features.CoffeeCatalog.IPublicCoffeeCatalogReader coffees) : ControllerBase
{
    [HttpGet("{slug}")]
    [HttpGet("by-slug/{slug}")]
    [ProducesResponseType<Response<PublicRoasterDetailsDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(string slug, CancellationToken ct)
    {
        var data = await discovery.GetRoasterAsync(slug, ct);
        if (data is not null)
        {
            var catalog = await coffees.RoasterOverviewAsync(slug, ct);
            var shelf = await coffees.RoasterShelfAsync(slug, 0, 9, null, ct);
            if (shelf is null) return NotFound();
            data = data with { Tags = catalog.Tags, AvailableCoffeeProducts = shelf.TotalAvailableCount,
                CoffeeShelf = new(shelf.TotalAvailableCount, 9, 18, shelf.HasMore, shelf.UpdatedAtUtc,
                    shelf.ShelfVersion, shelf.Items, shelf.PreviewItems) };
        }
        return data is null ? NotFound() : Ok(Response<PublicRoasterDetailsDto>.Success(data));
    }

    [HttpGet("{slug}/coffees")]
    [ProducesResponseType<Response<RoasterCoffeeShelfPageDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Coffees(string slug, CancellationToken ct, [FromQuery] int offset = 0,
        [FromQuery] int limit = 18, [FromQuery] string? shelfVersion = null)
    {
        var page = await coffees.RoasterShelfAsync(slug, offset, limit, shelfVersion, ct);
        return page is null ? NotFound() : Ok(Response<RoasterCoffeeShelfPageDto>.Success(page));
    }
}
