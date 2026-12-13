using System.Net;
using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Owner.CoffeeShelf;
using CoffeePeek.ShopsService.Controllers.Owner;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace CoffeePeek.ShopsService.Controllers;

/// <summary>Manage local bag availability for one assigned branch, not the roaster's online offers.</summary>
[ApiController]
[Route("api/owner/coffee-shops/{id:guid}/coffee-shelf")]
[Authorize]
[Tags("Owner")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<Response<OwnerCoffeeShelfDto>>(StatusCodes.Status200OK)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status404NotFound)]
public sealed class OwnerCoffeeShelfController(IMessageBus bus, IUserContext userContext) : ControllerBase
{
    /// <summary>Get current published packs and the shop profile revision.</summary>
    [HttpGet]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var query = new GetOwnerCoffeeShelfQuery(id, userContext.GetUserIdOrThrow());
        var response = await bus.InvokeAsync<Response<OwnerCoffeeShelfDto>>(query, ct);
        return response.IsSuccess ? Ok(response) : NotFound(response);
    }

    /// <summary>Replace all packs using If-Match with the revision from GET. An empty list clears the shelf.</summary>
    [HttpPut]
    [RequestSizeLimit(64 * 1024)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status428PreconditionRequired)]
    public async Task<IActionResult> Replace(Guid id, [FromBody] ReplaceOwnerCoffeeShelfRequest request,
        CancellationToken ct, [FromHeader(Name = "If-Match")] string? ifMatch = null)
    {
        if (ifMatch is null)
            return StatusCode(StatusCodes.Status428PreconditionRequired,
                Response<OwnerCoffeeShelfDto>.Error((HttpStatusCode)428, "If-Match is required."));
        if (Request.Headers.IfMatch.Count != 1 || !ShopProfileRevisionHeader.TryParse(ifMatch, out var revision) || revision is null)
            return BadRequest(Response<OwnerCoffeeShelfDto>.Error(HttpStatusCode.BadRequest,
                "If-Match must contain one nonnegative profile revision."));

        var command = new ReplaceOwnerCoffeeShelfCommand(id, userContext.GetUserIdOrThrow(), revision.Value, request.Items);
        try
        {
            var response = await bus.InvokeAsync<Response<OwnerCoffeeShelfDto>>(command, ct);
            return response.IsSuccess ? Ok(response) : StatusCode(response.StatusCode ?? 400, response);
        }
        catch (ConflictException ex)
        {
            return Conflict(Response<OwnerCoffeeShelfDto>.Error(HttpStatusCode.Conflict, ex.Message));
        }
    }
}
