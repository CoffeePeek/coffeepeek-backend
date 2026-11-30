using CoffeePeek.Contract.Dtos.EditorialCollections;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.EditorialCollections;
using CoffeePeek.ShopsService.Filters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;
namespace CoffeePeek.ShopsService.Controllers;

[ApiController, Authorize(Policy = RoleConsts.Moderator), Route("api/admin/editorial-collections")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[TypeFilter(typeof(EditorialCollectionExceptionFilter))]
public sealed class AdminEditorialCollectionsController(IEditorialCollectionsStore collections, IUserContext user, IMessageBus bus) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? query, [FromQuery] string? status, [FromQuery] string? scope,
        [FromQuery] Guid? cityId, CancellationToken ct, [FromQuery] int page = 1, [FromQuery] int pageSize = 20) =>
        Ok(Response<EditorialCollectionAdminPage>.Success(await collections.ListAdminAsync(query, status, scope, cityId, page, pageSize, ct)));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var row = await collections.GetAdminAsync(id, ct);
        return row == null ? NotFound() : Ok(Response<EditorialCollectionAdminDto>.Success(row));
    }

    [HttpGet("shop-options")]
    public async Task<IActionResult> ShopOptions([FromQuery] string? query, [FromQuery] Guid? cityId, [FromQuery] string? cursor,
        CancellationToken ct, [FromQuery] int limit = 20) =>
        Ok(Response<EditorialCollectionShopOptionsPage>.Success(await collections.ShopOptionsAsync(query, cityId, cursor, limit, ct)));

    [HttpGet("{id:guid}/preview")]
    public async Task<IActionResult> Preview(Guid id, [FromQuery] Guid? revisionId, CancellationToken ct)
    {
        var row = await collections.PreviewAsync(id, revisionId, ct);
        return row == null ? NotFound() : Ok(Response<EditorialCollectionRevisionDto>.Success(row));
    }

    [HttpGet("{id:guid}/history")]
    public async Task<IActionResult> History(Guid id, CancellationToken ct)
    {
        if (await collections.GetAdminAsync(id, ct) == null) return NotFound();
        return Ok(Response<EditorialCollectionHistoryDto[]>.Success(await collections.HistoryAsync(id, ct)));
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateEditorialCollectionRequest request, CancellationToken ct)
    {
        var row = await bus.InvokeAsync<EditorialCollectionAdminDto>(new CreateEditorialCollectionCommand(user.GetUserIdOrThrow(), request), ct);
        return CreatedAtAction(nameof(Get), new { id = row.Id }, Response<EditorialCollectionAdminDto>.Success(row));
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Save(Guid id, [FromBody] SaveEditorialCollectionRequest request, CancellationToken ct) =>
        Ok(Response<EditorialCollectionAdminDto>.Success(await bus.InvokeAsync<EditorialCollectionAdminDto>(
            new SaveEditorialCollectionCommand(user.GetUserIdOrThrow(), id, request), ct)));

    [HttpPost("{id:guid}/publish")]
    public async Task<IActionResult> Publish(Guid id, [FromBody] PublishEditorialCollectionRequest request, CancellationToken ct) =>
        Ok(Response<EditorialCollectionAdminDto>.Success(await bus.InvokeAsync<EditorialCollectionAdminDto>(
            new PublishEditorialCollectionCommand(user.GetUserIdOrThrow(), id, request), ct)));

    [HttpPost("{id:guid}/hide")]
    public async Task<IActionResult> Hide(Guid id, [FromBody] EditorialCollectionTransitionRequest request, CancellationToken ct) =>
        Ok(Response<EditorialCollectionAdminDto>.Success(await bus.InvokeAsync<EditorialCollectionAdminDto>(
            new HideEditorialCollectionCommand(user.GetUserIdOrThrow(), id, request), ct)));

    [HttpPost("{id:guid}/show")]
    public async Task<IActionResult> Show(Guid id, [FromBody] EditorialCollectionTransitionRequest request, CancellationToken ct) =>
        Ok(Response<EditorialCollectionAdminDto>.Success(await bus.InvokeAsync<EditorialCollectionAdminDto>(
            new ShowEditorialCollectionCommand(user.GetUserIdOrThrow(), id, request), ct)));
}
