using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Loyalty;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;
namespace CoffeePeek.ShopsService.Controllers;
/// <summary>Published Loyalty terms only. No account data or draft access.</summary>
[ApiController]
[AllowAnonymous]
[Route("api/loyalty/programs")]
[Tags("Loyalty")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class LoyaltyPublicProgramsController(IMessageBus bus, IConfiguration configuration) : ControllerBase
{
    [HttpGet("{id:guid}")]
    [ProducesResponseType<Response<LoyaltyPublicProgramDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> Program(Guid id, CancellationToken ct) => Send(new(id, null), ct);
    [HttpGet("by-shop/{slug}")]
    [ProducesResponseType<Response<LoyaltyPublicProgramDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> ByShop(string slug, CancellationToken ct) => Send(new(null, slug), ct);
    private async Task<IActionResult> Send(GetPublicLoyaltyProgramQuery query, CancellationToken ct)
    {
        if (!configuration.GetValue<bool>("Loyalty:ProgramsEnabled")) return StatusCode(503, new ErrorResponse("Loyalty programs are not enabled.", "FEATURE_DISABLED"));
        var response = await bus.InvokeAsync<Response<LoyaltyPublicProgramDto>>(query, ct);
        return response.IsSuccess ? Ok(response) : StatusCode(response.StatusCode ?? 400, response);
    }
}
