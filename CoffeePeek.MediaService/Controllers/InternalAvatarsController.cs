using CoffeePeek.Contract.Dtos.Avatars;
using CoffeePeek.MediaService.Handlers;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shared.Kernel.Response;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace CoffeePeek.MediaService.Controllers;

[ApiController]
[Route("internal/avatars")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InternalAvatarsController(ConfirmAvatarUploadHandler avatars, IUserContext user,
    IOptions<GatewayAuthOptions> auth) : ControllerBase
{
    [HttpPost("confirm")]
    [ProducesResponseType<Response<ConfirmedAvatarDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<Response<ConfirmedAvatarDto>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<Response<ConfirmedAvatarDto>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Confirm(ConfirmAvatarUploadRequest request, CancellationToken ct)
    {
        if (!GatewayAuthVerifier.IsTrusted(Request.Headers[GatewayHeaderConsts.XGatewayAuth], auth.Value.SecretKey)
            || user.GetUserId() is not { } ownerId) return Unauthorized();

        var result = await avatars.ConfirmAsync(request, ownerId, ct);
        return result.IsSuccess ? Ok(result) : StatusCode(result.StatusCode ?? 400, result);
    }
}
