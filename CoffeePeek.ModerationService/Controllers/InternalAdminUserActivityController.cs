using CoffeePeek.Contract.Dtos.Admin;
using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace CoffeePeek.ModerationService.Controllers;

[ApiController]
[Route("internal/admin/user-activity")]
[ApiExplorerSettings(IgnoreApi = true)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InternalAdminUserActivityController(IAdminUserEditActivityReader reader, IOptions<GatewayAuthOptions> auth) : ControllerBase
{
    [HttpPost("edits")]
    public async Task<IActionResult> Edits(AdminUserActivityEditsRequest request, CancellationToken ct)
    {
        if (!GatewayAuthVerifier.IsTrusted(Request.Headers[GatewayHeaderConsts.XGatewayAuth], auth.Value.SecretKey)) return Unauthorized();
        if (request.RequestIds.Contains(Guid.Empty)) return BadRequest("Request IDs must be nonempty.");
        return Ok(await reader.ReadAsync(request.RequestIds.Distinct().ToArray(), ct));
    }
}
