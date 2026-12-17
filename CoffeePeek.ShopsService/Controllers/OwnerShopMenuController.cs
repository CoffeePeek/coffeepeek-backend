using CoffeePeek.Contract.Dtos.Menu;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Admin.Menu;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wolverine;

namespace CoffeePeek.ShopsService.Controllers;

[ApiController]
[Route("api/owner/coffee-shops/{id:guid}/menu")]
[Authorize]
[Tags("Owner")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class OwnerShopMenuController(IMessageBus bus, IUserContext userContext) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) =>
        Result(await bus.InvokeAsync<Response<AdminShopMenuDto>>(
            new GetAdminShopMenuQuery(id, userContext.GetUserIdOrThrow()), ct));

    [HttpPut]
    [RequestSizeLimit(64 * 1024)]
    public async Task<IActionResult> Update(Guid id, [FromBody] OwnerShopMenuUpdate request,
        [FromHeader(Name = "If-Match")] string? ifMatch, CancellationToken ct)
    {
        if (ifMatch is null)
            return Result(Response<AdminShopMenuDto>.Error(System.Net.HttpStatusCode.PreconditionRequired, "If-Match is required."));
        if (!ShopProfileRevisionHeader.TryParse(ifMatch, out var revision) || revision is null)
            return Result(Response<AdminShopMenuDto>.Error(System.Net.HttpStatusCode.BadRequest, "Invalid menu revision."));
        if (request.Items is not { Count: > 0 } && request.OrderedSlugs is null)
            return Result(Response<AdminShopMenuDto>.Error(System.Net.HttpStatusCode.BadRequest, "Menu changes are required."));

        try
        {
            return Result(await bus.InvokeAsync<Response<AdminShopMenuDto>>(
                new UpdateAdminShopMenuCommand(id, request.Items ?? [], false, userContext.GetUserIdOrThrow(), revision)
                { OwnerOrderedSlugs = request.OrderedSlugs }, ct));
        }
        catch (ConflictException)
        {
            return MenuConflict();
        }
        catch (DbUpdateConcurrencyException)
        {
            return MenuConflict();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "IX_ShopMenus_CoffeeShopId" or "IX_ShopMenuItems_ShopMenuId_DrinkDefinitionId" })
        {
            return MenuConflict();
        }
    }

    private IActionResult MenuConflict() =>
        Result(Response<AdminShopMenuDto>.Error(System.Net.HttpStatusCode.Conflict, "Menu changed; reload and retry."));

    private IActionResult Result(Response<AdminShopMenuDto> response) =>
        response.IsSuccess ? Ok(response) : StatusCode(response.StatusCode ?? 400, response);
}
