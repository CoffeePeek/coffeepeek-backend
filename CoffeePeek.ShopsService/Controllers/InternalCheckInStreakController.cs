using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shops.Application.Features.CheckIn;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace CoffeePeek.ShopsService.Controllers;

[ApiController]
[Route("internal/check-ins/streak")]
[ApiExplorerSettings(IgnoreApi = true)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InternalCheckInStreakController(ICheckInStreakReader streak, IOptions<GatewayAuthOptions> auth) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(Guid userId, string timeZone, CancellationToken ct)
    {
        if (!GatewayAuthVerifier.IsTrusted(Request.Headers[GatewayHeaderConsts.XGatewayAuth], auth.Value.SecretKey))
            return Unauthorized();
        return Ok(await streak.ReadAsync(userId, timeZone, ct));
    }
}
