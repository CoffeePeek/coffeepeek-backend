using CoffeePeek.Moderation.Application.Features.Shop.GetAllModerationShops;
using Microsoft.AspNetCore.Mvc;

namespace CoffeePeek.ModerationService.Tests;

// Test-only controller exercises the same MVC query binding and automatic validation as the real queue.
[ApiController]
[Route("tests/moderation-shop-list")]
public sealed class ModerationShopListValidationProbeController : ControllerBase
{
    [HttpGet]
    public IActionResult Read([FromQuery] GetAllModerationShopsQuery request) => Ok(request);
}
