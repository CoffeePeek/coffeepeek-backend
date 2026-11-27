using CoffeePeek.Contract.Dtos.Attribution;
using CoffeePeek.Shops.Application.Features.Attribution;
using CoffeePeek.Shops.Domain.Aggregates.AttributionAggregate;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
namespace CoffeePeek.Shops.Persistance.Attribution;

public sealed partial class AttributionStore
{
    private AttributionHandoff Handoff(string token)
    {
        AttributionRules.Text(token, 4096);
        var payload = Read<AttributionHandoff>(secrets.UnprotectHandoff(token));
        if (payload.ExpiresAtUtc <= Now)
            throw new AttributionException("Download handoff expired.", 410, "HANDOFF_EXPIRED");
        return payload;
    }
    public Task<AttributionResult<AttributionDownloadDto>> DownloadAsync(AttributionDownloadRequest request, AttributionCall call, CancellationToken ct)
    {
        AttributionRules.Version(request.ContractVersion);
        AttributionRules.Require(request.Channel is "google_play" or "app_store" or "apk");
        return ExecuteAsync("download:" + (call.UserId?.ToString() ?? "functional"), request, call, async () =>
        {
            var link = request.Code is null ? null : await CodeAsync(request.Code, false, ct);
            AttributionTouch? touch = null;
            if (request.Receipt is not null)
            {
                touch = await ReceiptAsync(request.Receipt, call.UserId, ct);
                if (link is not null && touch.LinkId != link.Id)
                    throw new AttributionException("Receipt and link do not match.");
                if (link is null && touch.LinkId.HasValue)
                    link = await db.Set<AcquisitionLink>().SingleAsync(x => x.Id == touch.LinkId, ct);
            }
            var expires = Now.AddDays(options.Value.EvidenceDays);
            var token = secrets.ProtectHandoff(Serialize(new AttributionHandoff(request.Channel, link?.Code, touch?.Id, expires)));
            var channel = request.Channel switch
            {
                "google_play" => "android",
                "app_store" => "ios",
                _ => "apk"
            };
            return new AttributionDownloadDto("/download/" + channel + "?handoff=" + Uri.EscapeDataString(token), expires);
        }, ct);
    }
    public async Task<string> ApplyDownloadHandoffAsync(string channel, string token, string destination, CancellationToken ct)
    {
        var handoff = Handoff(token);
        var expected = channel switch
        {
            "android" => "google_play",
            "ios" => "app_store",
            _ => "apk"
        };
        AttributionRules.Require(handoff.Channel == expected);
        if (expected == "apk")
            return destination;
        var uri = new Uri(destination);
        AttributionRules.Require(uri.Scheme == "https" && uri.UserInfo.Length == 0 && uri.Host == (expected == "google_play" ? "play.google.com" : "apps.apple.com"));
        var query = QueryHelpers.ParseQuery(uri.Query).ToDictionary(x => x.Key, x => (string?)x.Value.ToString());
        if (expected == "google_play")
            query["referrer"] = "cp_handoff=" + token;
        else if (handoff.Code is not null && query.ContainsKey("pt"))
        {
            var link = await CodeAsync(handoff.Code, false, ct);
            var id = link.CampaignId ?? link.Id;
            query["ct"] = "cp_" + Convert.ToBase64String(id.ToByteArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }
        var builder = new UriBuilder(uri) { Query = "" };
        return QueryHelpers.AddQueryString(builder.Uri.AbsoluteUri, query);
    }
}
