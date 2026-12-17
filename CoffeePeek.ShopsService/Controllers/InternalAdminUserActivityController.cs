using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shops.Application.Features.Admin.Stats;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace CoffeePeek.ShopsService.Controllers;

[ApiController]
[Route("internal/admin/user-activity")]
[ApiExplorerSettings(IgnoreApi = true)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InternalAdminUserActivityController(IAdminUserActivitySourceReader reader, IOptions<GatewayAuthOptions> auth) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] DateTimeOffset? fromUtc, [FromQuery] DateTimeOffset? toUtc, CancellationToken ct)
    {
        if (!GatewayAuthVerifier.IsTrusted(Request.Headers[GatewayHeaderConsts.XGatewayAuth], auth.Value.SecretKey)) return Unauthorized();
        var to = toUtc?.UtcDateTime ?? DateTime.UtcNow;
        if (fromUtc?.UtcDateTime > to) return BadRequest("The period start must not follow its end.");
        return Ok(await reader.ReadAsync(fromUtc?.UtcDateTime, to, ct));
    }
}
