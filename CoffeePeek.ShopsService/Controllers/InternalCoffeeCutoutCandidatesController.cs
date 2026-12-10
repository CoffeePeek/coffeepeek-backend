using CoffeePeek.Shops.Application.Features.CoffeeCatalog;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace CoffeePeek.ShopsService.Controllers;

[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
[Route("internal/coffee-cutouts/candidates")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InternalCoffeeCutoutCandidatesController(ICoffeeCutoutCandidates candidates, IOptions<GatewayAuthOptions> auth) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct, [FromQuery] Guid? afterPhotoId = null, [FromQuery] int limit = 50)
    {
        if (!GatewayAuthVerifier.IsTrusted(Request.Headers[GatewayHeaderConsts.XGatewayAuth], auth.Value.SecretKey)) return Unauthorized();
        if (limit is < 1 or > 100) return BadRequest();
        return Ok(await candidates.ReadAsync(afterPhotoId, limit, ct));
    }
}
