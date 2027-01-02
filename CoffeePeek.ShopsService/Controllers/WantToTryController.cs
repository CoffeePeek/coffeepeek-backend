using CoffeePeek.Contract.Dtos.Discovery;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Discovery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace CoffeePeek.ShopsService.Controllers;

/// <summary>The current user's private list of coffee shops to visit. Only its size is public, in the profile.</summary>
[ApiController]
[Authorize]
[Route("api/v1/want-to-try")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesErrorResponseType(typeof(ErrorResponse))]
public sealed class WantToTryController(IWantToTryStore wantToTry, IUserContext user, IMessageBus bus) : ControllerBase
{
    /// <summary>Newest first; unavailable shops are left out.</summary>
    [HttpGet]
    [ProducesResponseType<Response<DiscoveryFavoriteItem[]>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken ct) =>
        Ok(Response<DiscoveryFavoriteItem[]>.Success(await wantToTry.ListAsync(user.GetUserIdOrThrow(), ct)));

    [HttpPut("{slug}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Add(string slug, CancellationToken ct) => SetAsync(slug, true, ct);

    [HttpDelete("{slug}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Remove(string slug, CancellationToken ct) => SetAsync(slug, false, ct);

    private async Task<IActionResult> SetAsync(string slug, bool wanted, CancellationToken ct)
    {
        await bus.InvokeAsync(new SetWantToTryCommand(user.GetUserIdOrThrow(), slug, wanted), ct);
        return NoContent();
    }
}
