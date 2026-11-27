using Wolverine;
using CoffeePeek.Contract.Dtos.Attribution;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Attribution;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
namespace CoffeePeek.ShopsService.Controllers;
/// <summary>Functional link resolution and explicitly permitted attribution observations.</summary>
[Route("api/v1/attribution")]
[Tags("Attribution")]
public sealed class AttributionController(IAttributionStore store, IMessageBus bus, IUserContext user, IOptions<AttributionOptions> options) : AttributionControllerBase(user)
{
    /// <summary>Read deployment capabilities without starting telemetry.</summary>
    [HttpGet("capabilities")]
    [ProducesResponseType<Response<object>>(200)]
    public IActionResult Capabilities() => Ok(Response<object>.Success(new
    {
        contractVersion = "1.0.0",
        supportedMajorVersions = new[] { 1 },
        analyticsEnabled = options.Value.AnalyticsEnabled,
        guestPlatforms = options.Value.GuestPlatforms,
        supportedEntryKinds = new[] { "tracked_link", "external", "handoff", "explicit_code" },
        publicLinkBaseUrl = options.Value.PublicBaseUrl.TrimEnd('/') + "/l/",
        attributionWindowDays = 30
    }));
    /// <summary>Resolve a functional destination without recording a click.</summary>
    [HttpPost("resolve")]
    [ProducesResponseType<Response<AttributionResolveDto>>(200)]
    public async Task<IActionResult> Resolve(AttributionResolveRequest request, CancellationToken ct)
    {
        Call();
        AttributionRules.Version(request.ContractVersion);
        return Ok(Response<AttributionResolveDto>.Success(await store.ResolveAsync(request.Code, ct)));
    }
    /// <summary>Observe a permitted entry and issue private evidence.</summary>
    [HttpPost("touches")]
    [ProducesResponseType<Response<AttributionTouchDto>>(201)]
    [ProducesResponseType<Response<AttributionTouchDto>>(200)]
    public async Task<IActionResult> Touch(AttributionTouchRequest request, CancellationToken ct)
    {
        var result = await bus.InvokeAsync<AttributionResult<AttributionTouchDto>>(new TouchAttributionCommand(request, Call()), ct);
        return Result(result);
    }
    /// <summary>Attach verified evidence to the authenticated account.</summary>
    [Authorize]
    [HttpPost("claim")]
    [ProducesResponseType<Response<AttributionClaimDto>>(200)]
    public async Task<IActionResult> Claim(AttributionClaimRequest request, CancellationToken ct) => Result(await bus.InvokeAsync<AttributionResult<AttributionClaimDto>>(new ClaimAttributionCommand(request, Call()), ct));
    /// <summary>Observe one permitted installation lifecycle.</summary>
    [HttpPost("installations")]
    [ProducesResponseType<Response<AttributionInstallationDto>>(201)]
    [ProducesResponseType<Response<AttributionInstallationDto>>(200)]
    public async Task<IActionResult> Installation(AttributionInstallationRequest request, CancellationToken ct) => Result(await bus.InvokeAsync<AttributionResult<AttributionInstallationDto>>(new InstallationAttributionCommand(request, Call()), ct));
    /// <summary>Issue a stateless store handoff.</summary>
    [HttpPost("download-intents")]
    [ProducesResponseType<Response<AttributionDownloadDto>>(201)]
    public async Task<IActionResult> Download(AttributionDownloadRequest request, CancellationToken ct) => Result(await bus.InvokeAsync<AttributionResult<AttributionDownloadDto>>(new DownloadAttributionCommand(request, Call()), ct));
    /// <summary>Revoke an observer and cancel its pending events.</summary>
    [HttpDelete("observer")]
    [ProducesResponseType(204)]
    public async Task<IActionResult> Revoke(CancellationToken ct)
    {
        await bus.InvokeAsync(new RevokeObserverAttributionCommand(ObserverToken() ?? throw new AttributionException("Observer credential required.", 401, "OBSERVER_INVALID")), ct);
        return NoContent();
    }
}
