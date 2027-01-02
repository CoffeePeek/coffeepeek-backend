using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Account.Application.Features.Notifications;
using CoffeePeek.Account.Application.Features.User.GetProfile;
using CoffeePeek.Contract.Dtos.PublicAddresses;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Response;
using Microsoft.AspNetCore.Mvc;
using Wolverine;
using CoffeePeek.Shared.Auth;

namespace CoffeePeek.AccountService.Controllers;

/// <summary>
/// Anonymous public profile addresses under the existing <c>api/Users</c> prefix.
/// Profile data uses the existing handler and rechecks visibility after resolving the address.
/// Every hidden case (unknown, retired, deleted or blocked) returns the same 404 with the framework's generic
/// ProblemDetails body and no user data.
/// </summary>
[ApiController]
[Route("api/Users")]
[Tags("User")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesErrorResponseType(typeof(ErrorResponse))]
public sealed class PublicUserAddressesController(IProfileAddressService addresses, IMessageBus bus, IUserBlockStore blocks, IUserContext? userContext = null,
    IStreakSnapshotClient? streaks = null, IWantToTryCountClient? wantToTry = null, IActivityLeaderboardReader? leaderboard = null, ILogger<PublicUserAddressesController>? log = null) : ControllerBase
{
    /// <summary>
    /// Resolves the current profile slug (case-insensitive) to the public profile and its address.
    /// <c>currentStreakDays</c> is counted in UTC calendar days.
    /// </summary>
    [HttpGet("by-slug/{slug}")]
    [HttpGet("{slug}")]
    [ProducesResponseType<PublicEntityEnvelope<PublicUserProfileResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> GetBySlug(string slug, CancellationToken ct)
    {
        var address = await addresses.ResolveAsync(slug, ct);
        if (address is null) return NotFound();

        if (userContext?.GetUserId() is { } viewer)
        {
            var outgoing = await blocks.FindOutgoingAsync(viewer, address.EntityId, ct);
            if (outgoing is not null)
                return Ok(new PublicEntityEnvelope<PublicUserProfileResponse>(
                    new PublicUserProfileResponse(outgoing.UserName, default, null, null, 0, 0)
                    { AuthorId = outgoing.AuthorId, IsBlockedByViewer = true }, PublicAddressDto.From(address)));
            if ((await blocks.ExcludedUserIdsAsync(viewer, ct)).Contains(address.EntityId)) return NotFound();
        }
        try
        {
            var response = await bus.InvokeAsync<Response<PublicUserProfileResponse>>(
                new GetPublicUserProfileCommand(address.EntityId) { ViewerId = userContext?.GetUserId() }, ct);
            if (response is not { IsSuccess: true, Data: not null }) return NotFound();
            var streakDays = StreakDaysAsync(address.EntityId, ct);
            var wantToTryCount = WantToTryCountAsync(address.EntityId, ct);
            var rank = CityRankAsync(address.EntityId, response.Data.City, ct);
            var profile = response.Data with
            {
                CurrentStreakDays = await streakDays, WantToTryCount = await wantToTryCount, LeaderboardRank = await rank
            };
            return Ok(new PublicEntityEnvelope<PublicUserProfileResponse>(profile, PublicAddressDto.From(address)));
        }
        catch (NotFoundException)
        {
            // The user was deleted or blocked between the resolve and the read. Answer exactly like an unknown slug,
            // never with the descriptive ErrorResponse the global exception handler would produce.
            return NotFound();
        }
    }

    private static readonly TimeSpan CityRankTimeout = TimeSpan.FromSeconds(5);

    /// <summary>The streak is decoration: a Shops outage shows no flame instead of failing the profile.</summary>
    private async Task<int> StreakDaysAsync(Guid userId, CancellationToken ct) => streaks is null ? 0
        : (await KnownAsync(async () => (await streaks.ReadAsync(userId, "UTC", ct)).Days, "streak", ct)).GetValueOrDefault();

    private async Task<int?> WantToTryCountAsync(Guid userId, CancellationToken ct) => wantToTry is null ? null
        : await KnownAsync(async () => await wantToTry.ReadAsync(userId, ct), "want-to-try count", ct);

    private async Task<int?> CityRankAsync(Guid userId, string? city, CancellationToken ct)
    {
        if (leaderboard is null) return null;
        // The counts come from two services; a profile does not wait for them as long as the ranking itself does.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(CityRankTimeout);
        return await KnownAsync(() => leaderboard.ReadCityRankAsync(userId, city, limit.Token), "city rank", ct);
    }

    /// <summary>Null, not zero, while the source is unavailable: clients hide an unknown number.</summary>
    private async Task<int?> KnownAsync(Func<Task<int?>> read, string name, CancellationToken ct)
    {
        try { return await read(); }
        catch (Exception ex) when (IsShopsOutage(ex, ct))
        {
            log?.LogWarning(ex, "Public profile {Value} is unavailable.", name);
            return null;
        }
    }

    private static bool IsShopsOutage(Exception ex, CancellationToken ct) =>
        !ct.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException
            or Polly.ExecutionRejectedException or ServiceUnavailableException;
}
