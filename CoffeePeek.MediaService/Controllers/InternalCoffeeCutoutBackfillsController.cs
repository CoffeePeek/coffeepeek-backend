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
        var id = await runs.CreateAsync(batchSize, ct);
        var status = await runs.StatusAsync(id, ct);
        return status is null ? NotFound() : Ok(status.Run);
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
        return await CommandResponseAsync(id, await runs.AdvanceAsync(id, ct), ct);
    }

    [HttpPost("runs/{id:guid}/{operation:regex(^(pause|resume|cancel|retry-failed)$)}")]
    public async Task<IActionResult> Control(Guid id, string operation, CancellationToken ct)
    {
        if (!Trusted) return Unauthorized();
        return await CommandResponseAsync(id, await runs.ControlAsync(id, operation, ct), ct);
    }

    private async Task<IActionResult> CommandResponseAsync(Guid id, CoffeeCutoutBackfillCommandResult result, CancellationToken ct) =>
        result.Outcome switch
        {
            CoffeeCutoutBackfillCommandOutcome.NotFound => NotFound(),
            CoffeeCutoutBackfillCommandOutcome.InvalidArgument => BadRequest(new { error = result.Error }),
            CoffeeCutoutBackfillCommandOutcome.RecipeConflict => Conflict(new { error = result.Error }),
            CoffeeCutoutBackfillCommandOutcome.Succeeded => (await runs.StatusAsync(id, ct)) is { } status
                ? Ok(status.Run)
                : NotFound(),
            _ => BadRequest()
        };
}
