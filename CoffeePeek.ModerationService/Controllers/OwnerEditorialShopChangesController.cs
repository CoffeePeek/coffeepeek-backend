using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Contract.Enums;
using CoffeePeek.Moderation.Application.Features.ShopChangeRequests;
using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Kernel.Response;
using Envelope = CoffeePeek.Shared.Kernel.Response.Response;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace CoffeePeek.ModerationService.Controllers;

[ApiController]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/ShopChangeRequests/owner-editorial")]
public sealed class OwnerEditorialShopChangesController(
    IMessageBus bus, IUserContext user, IOwnerEditorialShopPreflight preflight) : ControllerBase
{
    [HttpPost("{shopId:guid}")]
    [RequestSizeLimit(64 * 1024)]
    public async Task<IActionResult> Submit(Guid shopId, [FromBody] OwnerEditorialShopChange change, CancellationToken ct)
    {
        if (!change.IsValid())
            return BadRequest(Envelope.Error(400, "Invalid or unchanged editorial proposal."));

        var ownerId = user.GetUserIdOrThrow();
        var status = await preflight.ValidateAsync(shopId, ownerId, change, ct);
        if (status != 204)
            return status switch
            {
                400 => BadRequest(Envelope.Error(400, "Invalid or unchanged editorial proposal.")),
                404 => NotFound(Envelope.Error(404, "Shop not found.")),
                409 => Conflict(Envelope.Error(409, "Editorial fields changed; reload the shop and submit again.")),
                _ => StatusCode(503, Envelope.Error(503, "The editorial proposal could not be verified. Try again."))
            };

        var responseBody = await bus.InvokeAsync<Response<ShopChangeRequestDto>>(
            new CreateShopChangeRequestCommand(shopId, ShopChangeSection.OwnerEditorial,
                new ShopChangePayloadDto(OwnerEditorial: change)) { UserId = ownerId }, ct);
        return StatusCode(responseBody.IsSuccess ? 201 : responseBody.StatusCode ?? 400, responseBody);
    }
}
