using CoffeePeek.MediaService.Services.CoffeeCutouts;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace CoffeePeek.MediaService.Controllers;

[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
[Route("internal/coffee-cutouts")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InternalCoffeeCutoutBackfillsController(CoffeeCutoutBackfills runs,
    ICoffeeCutoutCandidateSource inventory, IOptions<GatewayAuthOptions> auth) : ControllerBase
{
    private bool Trusted => GatewayAuthVerifier.IsTrusted(Request.Headers[GatewayHeaderConsts.XGatewayAuth], auth.Value.SecretKey);

    [HttpGet("inventory")]
    public async Task<IActionResult> Inventory(CancellationToken ct, [FromQuery] Guid? afterPhotoId = null, [FromQuery] int limit = 50)
    {
        if (!Trusted) return Unauthorized();
        if (limit is < 1 or > 100) return BadRequest();
        return Ok(await inventory.ReadAsync(afterPhotoId, limit, ct));
    }

    [HttpPost("runs")]
    public async Task<IActionResult> Create(CancellationToken ct, [FromQuery] int batchSize = 25)
    {
        if (!Trusted) return Unauthorized();
        if (batchSize is < 1 or > 100) return BadRequest();
        return Ok(await runs.CreateAsync(batchSize, ct));
    }

    [HttpGet("runs/{id:guid}")]
    public async Task<IActionResult> Status(Guid id, CancellationToken ct)
    {
        if (!Trusted) return Unauthorized();
        var result = await runs.StatusAsync(id, ct);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPost("runs/{id:guid}/advance")]
    public async Task<IActionResult> Advance(Guid id, CancellationToken ct)
    {
        if (!Trusted) return Unauthorized();
        var result = await runs.AdvanceAsync(id, ct);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPost("runs/{id:guid}/{operation:regex(^(pause|resume|cancel|retry-failed)$)}")]
    public async Task<IActionResult> Control(Guid id, string operation, CancellationToken ct)
    {
        if (!Trusted) return Unauthorized();
        try
        {
            var result = await runs.ControlAsync(id, operation, ct);
            return result is null ? NotFound() : Ok(result);
        }
        catch (ArgumentException) { return BadRequest(); }
        catch (InvalidOperationException) { return Conflict(); }
    }
}
