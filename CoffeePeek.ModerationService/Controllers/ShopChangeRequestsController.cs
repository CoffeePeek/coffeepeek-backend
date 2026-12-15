using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Contract.Enums;
using CoffeePeek.Moderation.Application.Features.ShopChangeRequests;
using CoffeePeek.Moderation.Application.Abstractions;
using Envelope = CoffeePeek.Shared.Kernel.Response.Response;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shared.Kernel.Diagnostics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;
using CoffeePeek.Contract.Dtos.PublicAddresses;
using CoffeePeek.Moderation.Application.Services;
using CoffeePeek.Shared.Kernel.Options;
using Microsoft.Extensions.Options;

namespace CoffeePeek.ModerationService.Controllers;

[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/ShopChangeRequests")]
[Authorize]
[ProducesErrorResponseType(typeof(ErrorResponse))]
public class ShopChangeRequestsController(
    IMessageBus bus, IUserContext userContext, PublicModerationService discovery,
    IOptions<MediaPublicUrlOptions> mediaOptions) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<Response<PublicShopChangeRequestDto>>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(
        [FromBody] PublicCreateShopChangeRequest request,
        [FromServices] IShopShelfPreflight preflight,
        CancellationToken ct)
    {
        if (request.Section == ShopChangeSection.OwnerEditorial || request.Payload.OwnerEditorial is not null)
            return BadRequest(Envelope.Error(400, "Submit editorial proposals through the owner endpoint."));

        var shopTask = WriteStageTrace.MeasureAsync("shop_change", "shop_lookup",
            () => discovery.ResolveIdAsync("shops", request.Shop, ct));
        var payloadTask = WriteStageTrace.MeasureAsync("shop_change", "payload_lookup",
            () => discovery.PayloadAsync(request.Payload, ct));
        try
        {
            await Task.WhenAll(shopTask, payloadTask);
        }
        catch (Polly.ExecutionRejectedException) when (request.Section == ShopChangeSection.CoffeeShelf && !ct.IsCancellationRequested)
        {
            return StatusCode(503, Envelope.Error(503, "The shelf could not be verified. Try again."));
        }
        var command = new CreateShopChangeRequestCommand(await shopTask,
            request.Section, await payloadTask) { UserId = userContext.GetUserIdOrThrow() };
        if (command.Section == ShopChangeSection.CoffeeShelf)
        {
            try { ShopChangeRequestPayload.Serialize(command.Section, command.Payload); }
            catch (ArgumentException ex) { return BadRequest(Envelope.Error(400, ex.Message)); }
            var status = await preflight.ValidateAsync(
                command.ShopId, request.Shop.ToLowerInvariant(), command.Payload.CoffeeShelf!, ct);
            if (status != 204)
                return StatusCode(status, Envelope.Error(status, status switch
                {
                    409 => "The shelf changed. Reload before submitting.",
                    404 => "Shop not found.",
                    400 => "Invalid packs or no change to the shelf.",
                    _ => "The shelf could not be verified. Try again."
                }));
        }
        var response = WithPhotoUrls(await WriteStageTrace.MeasureAsync("shop_change", "commit",
            () => bus.InvokeAsync<Response<ShopChangeRequestDto>>(command, ct)));
        return response is { IsSuccess: true, Data: not null }
            ? StatusCode(StatusCodes.Status201Created, Response<PublicShopChangeRequestDto>.Success((await WriteStageTrace.MeasureAsync(
                "shop_change", "response_enrichment", () => discovery.ChangesAsync([response.Data], ct)))[0]))
            : StatusCode(response.StatusCode ?? StatusCodes.Status400BadRequest, response);
    }

    [HttpGet("mine")]
    [ProducesResponseType<Response<PublicPage<PublicShopChangeRequestDto>>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMine(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] ModerationStatus? status = null,
        [FromQuery] string? shop = null,
        [FromQuery] ShopChangeSection? section = null,
        CancellationToken ct = default)
    {
        var response = WithPhotoUrls(await bus.InvokeAsync<Response<ShopChangeRequestPageDto>>(
            new GetMyShopChangeRequestsQuery(
                userContext.GetUserIdOrThrow(), page, pageSize, status,
                shop is null ? null : await discovery.ResolveIdAsync("shops", shop, ct), section), ct));
        AddPagingHeaders(response.Data);
        if (response is not { IsSuccess: true, Data: not null }) return BadRequest(response);
        var data = response.Data;
        return Ok(Response<PublicPage<PublicShopChangeRequestDto>>.Success(new(await discovery.ChangesAsync(data.Items, ct),
            data.TotalItems, data.TotalPages, data.CurrentPage, data.PageSize)));
    }

    [HttpGet]
    [Authorize(Policy = RoleConsts.Moderator)]
    [ProducesResponseType<Response<ShopChangeRequestPageDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAll([FromQuery] GetShopChangeRequestsQuery query,
        CancellationToken ct, [FromQuery] bool includeShopSlug = false)
    {
        var response = WithPhotoUrls(await bus.InvokeAsync<Response<ShopChangeRequestPageDto>>(query, ct));
        AddPagingHeaders(response.Data);
        if (includeShopSlug && response is { IsSuccess: true, Data: { } page })
            return Ok(Response<ShopChangeRequestPageDto>.Success(page with
            {
                Items = await discovery.WithShopSlugsAsync(page.Items, ct)
            }, response.Message));
        return Ok(response);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType<Response<ShopChangeRequestDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct,
        [FromQuery] bool includeShopSlug = false)
    {
        var response = WithPhotoUrls(await bus.InvokeAsync<Response<ShopChangeRequestDto>>(
            new GetShopChangeRequestQuery(
                id,
                userContext.GetUserIdOrThrow(),
                userContext.HasAnyRole(RoleConsts.Moderator, RoleConsts.Admin)), ct));
        if (response is not { IsSuccess: true, Data: not null }) return NotFound(response);
        if (!userContext.HasAnyRole(RoleConsts.Moderator, RoleConsts.Admin))
            return Ok(Response<PublicShopChangeRequestDto>.Success((await discovery.ChangesAsync([response.Data], ct))[0]));
        if (!includeShopSlug) return Ok(response);
        var enriched = await discovery.WithShopSlugsAsync([response.Data], ct);
        return Ok(Response<ShopChangeRequestDto>.Success(enriched[0], response.Message));
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = RoleConsts.Moderator)]
    [ProducesResponseType<Response<ShopChangeRequestDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(
        Guid id,
        [FromBody] UpdateShopChangeRequestBody body,
        CancellationToken ct)
    {
        var response = WithPhotoUrls(await bus.InvokeAsync<Response<ShopChangeRequestDto>>(
            new UpdateShopChangeRequestCommand(
                id, body.Section, body.Payload, userContext.GetUserIdOrThrow()), ct));
        return response.IsSuccess
            ? Ok(response)
            : StatusCode(response.StatusCode ?? StatusCodes.Status400BadRequest, response);
    }

    // A separate route prevents older servers from silently approving the uncorrected proposal.
    [HttpPut("{id:guid}/approve-menu")]
    [Authorize(Policy = RoleConsts.Moderator)]
    [ProducesResponseType<Response>(StatusCodes.Status200OK)]
    [ProducesResponseType<Response>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<Response>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ApproveMenu(
        Guid id,
        [FromBody] ApproveMenuCorrection correction,
        [FromServices] IMenuDrinkCatalog drinks,
        CancellationToken ct)
    {
        if (correction.Prices is not { Length: > 0 } || string.IsNullOrWhiteSpace(correction.MenuReviewToken))
            return BadRequest(Envelope.Error(400, "A menu review token and changed prices are required."));

        var command = new DecideShopChangeRequestCommand(id, ModerationStatus.Approved, null, userContext.GetUserIdOrThrow())
        {
            MenuCorrection = correction,
            ActiveDrinks = await drinks.GetActiveAsync(ct)
        };
        var response = await bus.InvokeAsync<Response>(command, ct);
        return response.IsSuccess ? Ok(response) : StatusCode(response.StatusCode ?? StatusCodes.Status400BadRequest, response);
    }

    [HttpPut("{id:guid}/status")]
    [ProducesResponseType<Response>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<Response>(StatusCodes.Status409Conflict)]
    [Authorize(Policy = RoleConsts.Moderator)]
    [ProducesResponseType<Response>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Decide(
        Guid id,
        [FromBody] DecideShopChangeRequestBody body,
        [FromServices] IOwnerEditorialShopPreflight editorialPreflight,
        CancellationToken ct)
    {
        var moderatorId = userContext.GetUserIdOrThrow();
        if (body.Status == ModerationStatus.Approved)
        {
            var current = await bus.InvokeAsync<Response<ShopChangeRequestDto>>(
                new GetShopChangeRequestQuery(id, moderatorId, true), ct);
            if (current.Data is { Section: ShopChangeSection.OwnerEditorial, Status: ModerationStatus.Pending } proposal)
            {
                if (proposal.SubmittedByUserId == moderatorId)
                    return StatusCode(403, Envelope.Error(403, "Editorial approval requires a different reviewer."));
                if (proposal.Payload.OwnerEditorial is not { } change)
                    return BadRequest(Envelope.Error(400, "Editorial payload is missing."));
                var status = await editorialPreflight.ValidateAsync(proposal.ShopId, proposal.SubmittedByUserId, change, ct);
                if (status != 204)
                    return status switch
                    {
                        400 or 404 or 409 => Conflict(Envelope.Error(409,
                            "The editorial proposal is no longer applicable. Reject it and request a fresh proposal.")),
                        _ => StatusCode(503, Envelope.Error(503, "The editorial proposal could not be verified. Try again."))
                    };
            }
        }
        var response = await bus.InvokeAsync<Response>(
            new DecideShopChangeRequestCommand(
                id, body.Status, body.Comment, moderatorId), ct);
        if (response.IsSuccess && response.StatusCode == StatusCodes.Status202Accepted)
            return Accepted(response);
        return response.IsSuccess
            ? Ok(response)
            : StatusCode(response.StatusCode ?? StatusCodes.Status400BadRequest, response);
    }

    private Response<ShopChangeRequestDto> WithPhotoUrls(Response<ShopChangeRequestDto> response) =>
        response is { IsSuccess: true, Data: not null }
            ? Response<ShopChangeRequestDto>.Success(
                ShopChangeRequestPhotoUrls.Enrich(response.Data, mediaOptions.Value), response.Message)
            : response;

    private Response<ShopChangeRequestPageDto> WithPhotoUrls(Response<ShopChangeRequestPageDto> response) =>
        response is { IsSuccess: true, Data: not null }
            ? Response<ShopChangeRequestPageDto>.Success(response.Data with
            {
                Items = response.Data.Items.Select(item => ShopChangeRequestPhotoUrls.Enrich(item, mediaOptions.Value)).ToArray()
            }, response.Message)
            : response;

    private void AddPagingHeaders(ShopChangeRequestPageDto? page)
    {
        if (page is null) return;
        Response.Headers.TryAdd("X-Total-Count", page.TotalItems.ToString());
        Response.Headers.TryAdd("X-Total-Pages", page.TotalPages.ToString());
        Response.Headers.TryAdd("X-Current-Page", page.CurrentPage.ToString());
        Response.Headers.TryAdd("X-Page-Size", page.PageSize.ToString());
    }
}
