using Wolverine;
using CoffeePeek.Contract.Dtos.Attribution;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Attribution;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace CoffeePeek.ShopsService.Controllers;
/// <summary>Administrator-owned acquisition publishers, campaigns and immutable links.</summary>
[Authorize(Policy = RoleConsts.Admin)]
[Route("api/admin/v1")]
[Tags("Admin Attribution")]
public sealed class AdminAttributionController(IAttributionStore store, IMessageBus bus, IUserContext user) : AttributionControllerBase(user)
{
    /// <summary>Read supported sources and reporting capabilities.</summary>
    [HttpGet("acquisition-options")]
    [ProducesResponseType<Response<object>>(200)]
    public IActionResult Options() => Ok(Response<object>.Success(new
    {
        sources = AttributionRules.Sources.Where(x => x is not "unknown" and not "coffeepeek_user").Select(x => new { code = x, allowedMedia = AttributionRules.Media }),
        media = AttributionRules.Media,
        placements = AttributionRules.Placements,
        destinationKinds = new[] { "home", "catalog", "entity", "check_in" },
        reporting = new
        {
            linkStatsEnabled = false,
            downloadClicksAvailable = false
        }
    }));
    /// <summary>List publisher accounts.</summary>
    [HttpGet("acquisition-publishers")]
    [ProducesResponseType<Response<AttributionPage<AttributionPublisherDto>>>(200)]
    public async Task<IActionResult> Publishers([FromQuery] AttributionListQuery query, CancellationToken ct) => Ok(Response<AttributionPage<AttributionPublisherDto>>.Success(await store.ListPublishersAsync(query, ct)));
    /// <summary>Create an immutable publisher source identity.</summary>
    [HttpPost("acquisition-publishers")]
    [ProducesResponseType<Response<AttributionPublisherDto>>(201)]
    public async Task<IActionResult> CreatePublisher(AttributionCreatePublisherRequest request, CancellationToken ct)
    {
        var result = await bus.InvokeAsync<AttributionResult<AttributionPublisherDto>>(new CreatePublisherAttributionCommand(request, Call()), ct);
        Response.Headers.ETag = "\"" + result.Data.Revision + "\"";
        return Result(result, "/api/admin/v1/acquisition-publishers");
    }
    /// <summary>Update publisher presentation with optimistic concurrency.</summary>
    [HttpPatch("acquisition-publishers/{id:guid}")]
    [ProducesResponseType<Response<AttributionPublisherDto>>(200)]
    public async Task<IActionResult> PatchPublisher(Guid id, AttributionPatchPublisherRequest request, CancellationToken ct)
    {
        var result = await bus.InvokeAsync<AttributionPublisherDto>(new PatchPublisherAttributionCommand(id, request, ExpectedRevision(), ActorId), ct);
        return Versioned(result, result.Revision);
    }
    /// <summary>List campaigns.</summary>
    [HttpGet("acquisition-campaigns")]
    [ProducesResponseType<Response<AttributionPage<AttributionCampaignDto>>>(200)]
    public async Task<IActionResult> Campaigns([FromQuery] AttributionListQuery query, CancellationToken ct) => Ok(Response<AttributionPage<AttributionCampaignDto>>.Success(await store.CampaignsAsync(query, ct)));
    /// <summary>Create a campaign.</summary>
    [HttpPost("acquisition-campaigns")]
    [ProducesResponseType<Response<AttributionCampaignDto>>(201)]
    public async Task<IActionResult> CreateCampaign(AttributionCreateCampaignRequest request, CancellationToken ct)
    {
        var result = await bus.InvokeAsync<AttributionResult<AttributionCampaignDto>>(new CreateCampaignAttributionCommand(request, Call()), ct);
        Response.Headers.ETag = "\"" + result.Data.Revision + "\"";
        return Result(result, "/api/admin/v1/acquisition-campaigns");
    }
    /// <summary>Update campaign presentation with optimistic concurrency.</summary>
    [HttpPatch("acquisition-campaigns/{id:guid}")]
    [ProducesResponseType<Response<AttributionCampaignDto>>(200)]
    public async Task<IActionResult> PatchCampaign(Guid id, AttributionPatchCampaignRequest request, CancellationToken ct)
    {
        var result = await bus.InvokeAsync<AttributionCampaignDto>(new PatchCampaignAttributionCommand(id, request, ExpectedRevision(), ActorId), ct);
        return Versioned(result, result.Revision);
    }
    /// <summary>List acquisition links.</summary>
    [HttpGet("acquisition-links")]
    [ProducesResponseType<Response<AttributionPage<AttributionLinkDto>>>(200)]
    public async Task<IActionResult> Links([FromQuery] AttributionListQuery query, CancellationToken ct) => Ok(Response<AttributionPage<AttributionLinkDto>>.Success(await store.LinksAsync(query, ct)));
    /// <summary>Read a link and its revision.</summary>
    [HttpGet("acquisition-links/{id:guid}")]
    [ProducesResponseType<Response<AttributionLinkDto>>(200)]
    public async Task<IActionResult> Link(Guid id, CancellationToken ct)
    {
        var result = await store.LinkAsync(id, ct);
        return Versioned(result, result.Revision);
    }
    /// <summary>Create a marketing link.</summary>
    [HttpPost("acquisition-links")]
    [ProducesResponseType<Response<AttributionLinkDto>>(201)]
    public async Task<IActionResult> CreateLink(AttributionCreateLinkRequest request, CancellationToken ct)
    {
        var result = await bus.InvokeAsync<AttributionResult<AttributionLinkDto>>(new CreateLinkAttributionCommand(request, Call()), ct);
        Response.Headers.ETag = "\"" + result.Data.Revision + "\"";
        return Result(result, "/api/admin/v1/acquisition-links/" + result.Data.Id);
    }
    /// <summary>Update link controls with optimistic concurrency.</summary>
    [HttpPatch("acquisition-links/{id:guid}")]
    [ProducesResponseType<Response<AttributionLinkDto>>(200)]
    public async Task<IActionResult> PatchLink(Guid id, AttributionPatchLinkRequest request, CancellationToken ct)
    {
        var result = await bus.InvokeAsync<AttributionLinkDto>(new PatchLinkAttributionCommand(id, request, ExpectedRevision(), ActorId), ct);
        return Versioned(result, result.Revision);
    }
    /// <summary>Report that statistics are unavailable until reporting is enabled.</summary>
    [HttpGet("acquisition-links/{id:guid}/stats")]
    [ProducesResponseType<ErrorResponse>(503)]
    public IActionResult Stats(Guid id) => StatusCode(503, new ErrorResponse("Acquisition reporting is not enabled.", "DEPENDENCY_UNAVAILABLE"));
}
