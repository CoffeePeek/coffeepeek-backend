using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using CoffeePeek.Contract.Dtos.Attribution;
namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>Pure validation and source normalization shared by module adapters.</summary>
public static partial class AttributionRules
{
    public static readonly string[] Sources = ["instagram", "threads", "telegram", "google", "yandex", "bing", "partner", "newsletter", "offline", "coffeepeek_user", "app_store", "google_play", "unknown"];
    public static readonly string[] Media = ["organic_social", "paid_social", "organic_search", "paid_search", "referral", "email", "qr", "unknown"];
    public static readonly string[] Placements = ["profile_bio", "story", "post", "ad", "qr_counter", "qr_table", "qr_menu", "landing", "shop_detail", "coffee_detail", "roaster_detail", "profile", "check_in", "collection", "settings"];
    /// <summary>Where the app shows its own share button. Advertising placements belong to marketing links only.</summary>
    public static readonly string[] SharePlacements = ["shop_detail", "coffee_detail", "roaster_detail", "profile", "check_in", "collection", "settings"];
    public static AttributionSourceDto Unknown => new("unknown", "unknown", null, null, null);
    [GeneratedRegex("\\A[a-z][a-z0-9_]{0,63}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();
    [GeneratedRegex("\\A[A-Za-z0-9_-]{16,256}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex PublicCodePattern();
    [GeneratedRegex("\\A[0-9]+(?:[._][0-9]+){0,3}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();
    [GeneratedRegex("\\A[A-Za-z0-9._+-]{1,64}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex AppVersionPattern();
    [GeneratedRegex("[^A-Za-z0-9._+-]+", RegexOptions.CultureInvariant)]
    private static partial Regex UnsupportedAppVersionPattern();
    public static void Require(bool valid, string message = "Invalid attribution request.",
        [CallerArgumentExpression(nameof(valid))] string? rule = null)
    {
        if (!valid)
            throw new AttributionException(message, rule: rule);
    }
    public static string Text(string? value, int max = 120,
        [CallerArgumentExpression(nameof(value))] string? field = null)
    {
        Require(!string.IsNullOrWhiteSpace(value) && value.Trim().Length <= max, rule: $"{field} is 1-{max} characters");
        return value!.Trim();
    }
    public static string Code(string? value, [CallerArgumentExpression(nameof(value))] string? field = null)
    {
        Require(value is not null && CodePattern().IsMatch(value), rule: field + " is a lowercase code");
        return value!;
    }
    public static string PublicCode(string? value, [CallerArgumentExpression(nameof(value))] string? field = null)
    {
        Require(value is not null && PublicCodePattern().IsMatch(value), rule: field + " is a public code");
        return value!;
    }
    public static void Version(int version) => Require(version == 1, "Unsupported attribution contract version.");
    /// <summary>
    /// The version as it is stored in events: "2.4.2 (3575)" becomes "2.4.2-3575". Without this the sender would silently
    /// drop an event the client was already told is accepted.
    /// </summary>
    public static string AppVersion(string? value)
    {
        var version = UnsupportedAppVersionPattern().Replace(Text(value, 64), "-").Trim('-');
        Require(IsAppVersion(version), "Invalid app version.");
        return version;
    }
    public static bool IsAppVersion(string value) => AppVersionPattern().IsMatch(value);
    public static void Page(AttributionListQuery q)
    {
        Require(q.Page >= 1 && q.Page <= 100000 && q.PageSize is >= 1 and <= 100);
        if (q.State is not null)
            Require(q.State is "active" or "archived" or "revoked");
        if (q.Source is not null)
            Require(Sources.Contains(q.Source));
        if (q.Kind is not null)
            Require(q.Kind is "marketing" or "user_share");
    }
    public static void Context(AttributionClientContext? c, Guid? actor)
    {
        Require(c is not null);
        AppVersion(c!.AppVersion);
        Text(c.SdkDistinctId, 200);
        Require(c.SdkDistinctId.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_'), "Invalid SDK identifier.");
        Require(c.Platform is "web" or "android" or "ios" && c.Environment is "production" or "development" or "staging");
        Require(c.PermissionPolicyVersion == "acquisition-v1");
        Require(c.Platform == "web" ? c.PermissionBasis == "browser_opt_in" : c.PermissionBasis == (actor.HasValue ? "account_preference" : "guest_opt_in"));
        if (actor.HasValue)
            Require(c.SdkDistinctId == actor.Value.ToString(), "SDK identity does not match the authenticated account.");
        if (c.SessionId is not null)
            Require(Guid.TryParse(c.SessionId, out _));
        if (c.Device is { } d)
        {
            Require(d.Os is "ios" or "android" or "windows" or "macos" or "linux" or "other" or "unknown");
            Require(d.DeviceType is "mobile" or "tablet" or "desktop" or "unknown");
            Require(d.Browser is null or "safari" or "chrome" or "firefox" or "edge" or "other" or "unknown");
            if (d.OsVersion is not null)
                Require(d.OsVersion.Length <= 32 && VersionPattern().IsMatch(d.OsVersion));
        }
    }
    public static void Destination(AttributionDestinationDto? d)
    {
        Require(d is not null);
        var fields = new[] { d!.Catalog is not null, d.EntityType is not null, d.Slug is not null, d.Id.HasValue, d.PublicSlug is not null }.Count(x => x);
        switch (d.Kind)
        {
            case "home":
                Require(fields == 0);
                break;
            case "catalog":
                Require(fields == 1 && d.Catalog is "shops" or "roasters" or "coffees");
                break;
            case "entity":
                Require(fields == 2 && d.EntityType is "coffee_shop" or "roaster" or "coffee" or "user");
                Require(CoffeePeek.Shared.Domain.PublicAddresses.PublicSlug.IsValid(d.Slug));
                break;
            case "check_in":
                Require(fields == 1 && d.Id.HasValue && d.Id != Guid.Empty);
                break;
            case "collection":
                Require(fields == 1 && CoffeePeek.Shared.Domain.PublicAddresses.PublicSlug.IsValid(d.PublicSlug));
                break;
            default:
                throw new AttributionException("Invalid link destination.", 400, "INVALID_DESTINATION");
        }
    }
    public static void Entry(AttributionEntryDto? e)
    {
        Require(e is not null);
        switch (e!.Kind)
        {
            case "tracked_link":
            case "explicit_code":
                PublicCode(e.Code);
                Require(e.LandingPath is null && e.Utm is null && e.ReferrerOrigin is null && e.HandoffToken is null && e.Transport is null);
                break;
            case "handoff":
                Text(e.HandoffToken, 4096);
                Require(e.Transport is "play_referrer" or "reopened_link");
                Require(e.Code is null && e.LandingPath is null && e.Utm is null && e.ReferrerOrigin is null);
                break;
            case "external":
                Require(e.Code is null && e.HandoffToken is null && e.Transport is null);
                Require(e.LandingPath is { Length: > 0 and <= 512 } p && p.StartsWith('/') && !p.StartsWith("//") && p.IndexOfAny(['?', '#', '\\', '\r', '\n']) < 0);
                if (e.ReferrerOrigin is not null)
                    Require(Uri.TryCreate(e.ReferrerOrigin, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" && uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0 && uri.AbsolutePath == "/" && e.ReferrerOrigin.Length <= 255);
                if (e.Utm is { } u)
                    foreach (var value in new[] { u.Source, u.Medium, u.Campaign, u.Content })
                        if (value is not null)
                            Code(value);
                break;
            default:
                throw new AttributionException("Invalid entry kind.");
        }
    }
    public static void Source(string source, string medium, string placement)
    {
        Require(Sources.Contains(source) && source != "coffeepeek_user" && source != "unknown" && Media.Contains(medium) && Placements.Contains(placement));
    }
    public static string? ProfileUrl(string source, string? value)
    {
        if (value is null)
            return null;
        Require(value.Length <= 2048 && Uri.TryCreate(value, UriKind.Absolute, out _));
        var u = new Uri(value);
        Require(u.Scheme == "https" && u.UserInfo.Length == 0 && u.Query.Length == 0 && u.Fragment.Length == 0 && u.IsDefaultPort);
        var host = u.IdnHost.ToLowerInvariant();
        var valid = source switch
        {
            "instagram" => host is "instagram.com" or "www.instagram.com",
            "threads" => host is "threads.com" or "www.threads.com" or "threads.net" or "www.threads.net",
            "telegram" => host == "t.me",
            "google" => host is "google.com" or "www.google.com",
            "yandex" => host is "yandex.ru" or "yandex.by",
            "bing" => host is "bing.com" or "www.bing.com",
            "app_store" => host == "apps.apple.com",
            "google_play" => host == "play.google.com",
            _ => false
        };
        Require(valid, "Profile host is not allowed for this source.");
        return u.AbsoluteUri;
    }
    public static AttributionSourceDto External(AttributionEntryDto e)
    {
        if (e.Utm is { } u && u.Source is not null && Sources.Contains(u.Source) && u.Source is not "unknown" and not "coffeepeek_user" && u.Medium is not null && Media.Contains(u.Medium))
            return new(u.Source, u.Medium, null, null, u.Content is not null && Placements.Contains(u.Content) ? u.Content : null);
        var origin = e.ReferrerOrigin is null ? null : new Uri(e.ReferrerOrigin);
        var host = origin is null || !origin.IsDefaultPort ? null : origin.IdnHost.ToLowerInvariant();
        var source = host switch
        {
            "google.com" or "www.google.com" or "google.by" or "www.google.by" => "google",
            "yandex.ru" or "yandex.by" or "www.yandex.ru" or "www.yandex.by" => "yandex",
            "bing.com" or "www.bing.com" => "bing",
            "instagram.com" or "www.instagram.com" or "l.instagram.com" => "instagram",
            "threads.net" or "www.threads.net" or "threads.com" or "www.threads.com" => "threads",
            "t.me" or "telegram.org" => "telegram",
            _ => "unknown"
        };
        return source == "unknown" ? Unknown : new(source, source is "google" or "yandex" or "bing" ? "organic_search" : "organic_social", null, null, null);
    }
}
