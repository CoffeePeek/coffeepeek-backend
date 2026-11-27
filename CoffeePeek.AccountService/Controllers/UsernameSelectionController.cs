using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Account.Application.Common.Options;
using CoffeePeek.Account.Application.Features.User.SelectUsername;
using CoffeePeek.AccountService.Controllers.Contracts;
using CoffeePeek.Contract.Dtos.PublicAddresses;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Kernel.Response;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Wolverine;

namespace CoffeePeek.AccountService.Controllers;

[ApiController]
[Authorize]
[Route("api/Users/me/username-selection")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class UsernameSelectionController(IMessageBus bus, IUserContext userContext) : ControllerBase
{
    [HttpPut]
    [ProducesResponseType<Response<PublicUsernameSelectionResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Select(UsernameSelectionRequest request,
        [FromServices] IProfileAddressService addresses, [FromServices] IOptions<PublicAddressOptions> flags,
        CancellationToken ct)
    {
        var owner = userContext.GetUserIdOrThrow();
        var result = await bus.InvokeAsync<UpdateEntityResponse<string>>(new SelectUsernameCommand(owner, request.Username), ct);
        if (result is not { IsSuccess: true, Data: not null }) return BadRequest(result);
        var address = flags.Value.Enabled ? (await addresses.GetByIdsAsync([owner], ct)).SingleOrDefault() : null;
        return Ok(Response<PublicUsernameSelectionResponse>.Success(new(result.Data, false,
            address is null ? null : PublicAddressDto.From(address))));
    }
}
