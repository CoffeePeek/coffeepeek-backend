using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.CheckIn;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Wolverine;

namespace CoffeePeek.ShopsService.Controllers;

[ApiController]
[Route("api/admin/check-ins")]
[Authorize(Policy = RoleConsts.Moderator)]
[Tags("Admin")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminCheckInRemovalController(IMessageBus bus, IUserContext userContext) : ControllerBase
{
    [HttpPut("{id:guid}/removal")]
    [ProducesResponseType<Response>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Remove(Guid id, RemoveCheckInByModeratorRequest request, CancellationToken ct)
    {
        try
        {
            var command = new RemoveCheckInByModeratorCommand(id, userContext.GetUserIdOrThrow(),
                request.ExpectedRevision, request.Reason);
            return Ok(await bus.InvokeAsync<Response>(command, ct));
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("Чекин изменился. Обновите список и повторите удаление.");
        }
    }
}
