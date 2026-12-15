using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Repositories;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CoffeePeek.ShopsService.Controllers;

[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InternalOwnerEditorialShopChangeController(
    ShopsDbContext db, IOptions<GatewayAuthOptions> options) : ControllerBase
{
    [HttpPost("internal/owner-editorial-shop-changes/{id:guid}/validate")]
    [RequestSizeLimit(64 * 1024)]
    public async Task<IActionResult> Validate(Guid id, [FromQuery] Guid ownerId,
        [FromBody] OwnerEditorialShopChange change, CancellationToken ct)
    {
        if (!GatewayAuthVerifier.IsTrusted(Request.Headers[GatewayHeaderConsts.XGatewayAuth], options.Value.SecretKey))
            return Unauthorized();

        var shop = await db.Shops.AsNoTracking().Include(x => x.ShopTags)
            .Where(x => x.Id == id && x.OwnerUserId == ownerId).AsSingleQuery().SingleOrDefaultAsync(ct);
        var (status, _) = await OwnerEditorialShopChangePolicy.CheckAsync(db, shop, ownerId, change, ct);
        return StatusCode(status);
    }
}
