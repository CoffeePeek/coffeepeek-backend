using CoffeePeek.Contract.Dtos.Admin;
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
    public Task<IActionResult> Get([FromQuery] DateTimeOffset? fromUtc, [FromQuery] DateTimeOffset? toUtc, CancellationToken ct) =>
        ReadAsync(reader.ReadAsync, fromUtc, toUtc, ct);

    /// <summary>The same counts limited to what everyone can see; the source of the public ranking.</summary>
    [HttpGet("public")]
    public Task<IActionResult> GetPublic([FromQuery] DateTimeOffset? fromUtc, [FromQuery] DateTimeOffset? toUtc, CancellationToken ct) =>
        ReadAsync(reader.ReadPublicAsync, fromUtc, toUtc, ct);

    private async Task<IActionResult> ReadAsync(Func<DateTime?, DateTime, CancellationToken, Task<AdminUserActivitySourceDto>> read,
        DateTimeOffset? fromUtc, DateTimeOffset? toUtc, CancellationToken ct)
    {
        if (!GatewayAuthVerifier.IsTrusted(Request.Headers[GatewayHeaderConsts.XGatewayAuth], auth.Value.SecretKey)) return Unauthorized();
        var to = toUtc?.UtcDateTime ?? DateTime.UtcNow;
        if (fromUtc?.UtcDateTime > to) return BadRequest("The period start must not follow its end.");
        return Ok(await read(fromUtc?.UtcDateTime, to, ct));
    }
}
