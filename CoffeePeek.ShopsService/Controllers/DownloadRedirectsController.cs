using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.AppDownloads;
using CoffeePeek.Shops.Application.Observability;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;
using CoffeePeek.Shops.Application.Features.Attribution;
using Microsoft.AspNetCore.WebUtilities;

namespace CoffeePeek.ShopsService.Controllers;

/// <summary>Stable public download redirects.</summary>
[ApiController]
[Route("download")]
[AllowAnonymous]
[Tags("App Downloads")]
[ProducesErrorResponseType(typeof(ErrorResponse))]
public class DownloadRedirectsController(IMessageBus bus, ILogger<DownloadRedirectsController> logger) : ControllerBase
{
    [HttpGet("android")]
    public Task<IActionResult> Android(CancellationToken ct) => RedirectChannel("android", ct);

    [HttpGet("apk")]
    public Task<IActionResult> Apk(CancellationToken ct) => RedirectChannel("apk", ct);

    [HttpGet("ios")]
    public Task<IActionResult> Ios(CancellationToken ct) => RedirectChannel("ios", ct);

    [HttpGet("auto")]
    public IActionResult Auto()
    {
        SetRedirectCacheHeaders();

        var userAgent = Request.Headers.UserAgent.ToString();
        if (userAgent.Contains("Android", StringComparison.OrdinalIgnoreCase))
            return Redirect(PreserveHandoff(AppDownloadRoutes.AndroidUrl));

        if (userAgent.Contains("iPhone", StringComparison.OrdinalIgnoreCase) ||
            userAgent.Contains("iPad", StringComparison.OrdinalIgnoreCase))
            return Redirect(PreserveHandoff(AppDownloadRoutes.IosUrl));

        return Redirect(AppDownloadRoutes.DownloadPageUrl);
    }

    private async Task<IActionResult> RedirectChannel(string channel, CancellationToken ct)
    {
        SetRedirectCacheHeaders();

        var userAgent = Request.Headers.UserAgent.ToString();
        var rawReferer = Request.Headers.Referer.ToString();
        var referer = Uri.TryCreate(rawReferer, UriKind.Absolute, out var referrerUri) && referrerUri.Scheme is "https" or "http"
            ? referrerUri.GetLeftPart(UriPartial.Authority) : null;
        var country = Request.Headers.TryGetValue("CF-IPCountry", out var countryHeader)
            ? countryHeader.FirstOrDefault()
            : null;
        var response = await bus.InvokeAsync<Response<string>>(
            new GetAppDownloadRedirectQuery(channel), ct);

        if (!response.IsSuccess)
            return NotFound(response);

        var analytics = new RecordAppDownloadRedirectCommand(
            Guid.NewGuid(), channel, userAgent, referer, country);
        try
        {
            // Production Wolverine configuration persists local queues in PostgreSQL.
            await bus.PublishAsync(analytics);
        }
        catch (Exception queueException) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(queueException,
                "Could not queue download redirect analytics {EventId} for {Channel}; trying a direct durable write",
                analytics.EventId, channel);
            try
            {
                // If queue persistence failed while PostgreSQL is still available, run the
                // idempotent handler inline. The same EventId is safe if the first attempt
                // actually queued but failed before acknowledging the enqueue.
                await bus.InvokeAsync(analytics, ct);
                ShopsTelemetry.RedirectAnalyticsFallbackUsed(channel);
            }
            catch (Exception writeException) when (!ct.IsCancellationRequested)
            {
                // This analytics sample is now unconfirmed. Keep the resolved redirect
                // available, and surface the loss risk to operations instead of implying
                // that a later retry is guaranteed.
                ShopsTelemetry.RedirectAnalyticsUnconfirmed(channel);
                logger.LogError(writeException,
                    "Download redirect analytics {EventId} for {Channel} could not be confirmed after queue and direct write failures",
                    analytics.EventId, channel);
            }
        }

        var destination = response.Data;
        var handoff = Request.Query["handoff"].ToString();
        if (handoff.Length is > 0 and <= 4096)
        {
            try
            {
                destination = await bus.InvokeAsync<string>(new ApplyDownloadHandoffQuery(channel, handoff, destination), ct);
            }
            catch (AttributionException) { /* Invalid/expired analytics context never blocks a configured download. */ }
        }
        return Redirect(destination);
    }

    private string PreserveHandoff(string path)
    {
        var token = Request.Query["handoff"].ToString();
        return token.Length is > 0 and <= 4096 ? QueryHelpers.AddQueryString(path, "handoff", token) : path;
    }

    private void SetRedirectCacheHeaders()
    {
        Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
        Response.Headers.Pragma = "no-cache";
        Response.Headers.Expires = "0";
        Response.Headers["Referrer-Policy"] = "no-referrer";
    }
}
