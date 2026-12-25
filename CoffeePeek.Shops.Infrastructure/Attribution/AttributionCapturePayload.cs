using System.Text.Json;
using System.Text.Json.Nodes;
using CoffeePeek.Shops.Application.Features.Attribution;
namespace CoffeePeek.Shops.Infrastructure.Attribution;

/// <summary>Last-mile allowlist. Copies only the frozen event; never emits request URL, secrets, form data or arbitrary properties.</summary>
public static class AttributionCapturePayload
{
    private static readonly HashSet<string> Ids = ["event_id", "campaign_id", "publisher_account_id", "link_id", "share_id", "click_id", "touch_id", "installation_id", "conversion_id"];
    private static readonly HashSet<string> Codes = ["placement", "entry_point", "campaign_code"];
    public static bool TryRead(AttributionDeliveryItem item, out JsonObject? payload)
    {
        payload = null;
        try
        {
            if (item.PayloadJson.Length > 20000 || JsonNode.Parse(item.PayloadJson) is not JsonObject root)
                return false;
            if (root.Any(x => x.Key is not ("event" or "uuid" or "distinct_id" or "timestamp" or "session_id" or "options" or "properties")))
                return false;
            // Npgsql truncates 100ns ticks to PostgreSQL microseconds; preserve the more precise frozen JSON timestamp.
            if (root["event"]?.GetValue<string>() != item.Event || item.Event is not ("share_link_created" or "acquisition_touch_observed" or "link_opened" or "installation_observed" or "attribution_attached" or "account_registered" or "check_in_creation_confirmed") ||
                !Guid.TryParse(root["uuid"]?.GetValue<string>(), out var uuid) || uuid != item.Id ||
                !DateTimeOffset.TryParse(root["timestamp"]?.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture, out var occurred) || occurred.UtcTicks / 10 != item.OccurredAtUtc.UtcTicks / 10)
                return false;
            var distinct = root["distinct_id"]?.GetValue<string>();
            if (string.IsNullOrEmpty(distinct) || distinct.Length > 200 || !distinct.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') ||
                item.UserId.HasValue && distinct != item.UserId.Value.ToString())
                return false;
            if (root["session_id"] is { } session && !Guid.TryParse(session.GetValue<string>(), out _))
                return false;
            if (root["options"] is not JsonObject options || options.Any(x => x.Key is not ("process_person_profile" or "disable_skew_correction")) ||
                options["process_person_profile"]?.GetValue<bool>() != item.UserId.HasValue)
                return false;
            if (root["properties"] is not JsonObject properties || System.Text.Encoding.UTF8.GetByteCount(properties.ToJsonString()) > 8192)
                return false;
            foreach (var (name, value) in properties)
            {
                if (value is null)
                    return false;
                if (Ids.Contains(name))
                {
                    if (!Guid.TryParse(value.GetValue<string>(), out _))
                        return false;
                    continue;
                }
                if (Codes.Contains(name))
                {
                    var code = value.GetValue<string>();
                    if (code.Length is < 1 or > 64 || !code.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
                        return false;
                    continue;
                }
                var valid = name switch
                {
                    "event_schema_version" => value.GetValue<int>() == 2,
                    "attribution_schema_version" or "attribution_model_version" => value.GetValue<int>() == 1,
                    "event_origin" => value.GetValue<string>() == "server",
                    "app" => value.GetValue<string>() == "coffee-peek-backend",
                    "platform" or "page_type" => value.GetValue<string>() == "server",
                    "auth_state" => value.GetValue<string>() == (item.UserId.HasValue ? "signed_in" : "guest"),
                    "environment" => value.GetValue<string>() is "production" or "staging" or "development",
                    "app_version" or "client_app_version" => Version(value.GetValue<string>()),
                    "attribution_status" => value.GetValue<string>() is "known" or "unknown" or "pending",
                    "acquisition_source" => AttributionRules.Sources.Contains(value.GetValue<string>()),
                    "acquisition_medium" => AttributionRules.Media.Contains(value.GetValue<string>()),
                    "attribution_method" => value.GetValue<string>() is "unknown" or "no_signal" or "tracked_link" or "explicit_code" or "utm" or "referrer" or "play_referrer" or "reopened_link",
                    "client_platform" => value.GetValue<string>() is "web" or "android" or "ios",
                    "client_app" => value.GetValue<string>() is "coffee-peek" or "coffee-peek-android" or "coffee-peek-ios",
                    "client_os" => value.GetValue<string>() is "ios" or "android" or "windows" or "macos" or "linux" or "other" or "unknown",
                    "client_os_version" => value.GetValue<string>() is { Length: > 0 and <= 32 } os && os.All(c => char.IsAsciiDigit(c) || c is '.' or '_'),
                    "client_browser" => value.GetValue<string>() is "safari" or "chrome" or "firefox" or "edge" or "other" or "unknown",
                    "client_device_type" => value.GetValue<string>() is "mobile" or "tablet" or "desktop" or "unknown",
                    "install_channel" => value.GetValue<string>() is "google_play" or "app_store" or "apk" or "unknown",
                    "first_run_observed" => value.GetValueKind() is JsonValueKind.True or JsonValueKind.False,
                    "association" => value.GetValue<string>() is "pre_registration" or "recovered_after_signup" or "existing_account",
                    "share_method" => value.GetValue<string>() is "clipboard" or "system_share",
                    "conversion_kind" => value.GetValue<string>() is "registration" or "check_in",
                    "attribution_unknown_reason" => value.GetValue<string>() is "no_signal" or "unregistered_source" or "legacy_client" or "expired_evidence" or "unsupported_install_path" or "late_observation" or "dependency_unavailable",
                    _ => false
                };
                if (!valid)
                    return false;
            }
            foreach (var name in new[] { "event_id", "event_schema_version", "attribution_schema_version", "attribution_model_version", "event_origin", "app", "platform", "app_version", "environment", "auth_state", "page_type", "attribution_status", "acquisition_source", "acquisition_medium", "attribution_method", "client_platform", "client_app", "client_app_version" })
                if (!properties.ContainsKey(name))
                    return false;
            if (Guid.Parse(properties["event_id"]!.GetValue<string>()) != item.Id)
                return false;
            string[] required = item.Event switch
            {
                "share_link_created" => ["share_id", "link_id", "placement"],
                "acquisition_touch_observed" => ["touch_id"],
                "link_opened" => ["link_id", "click_id", "touch_id"],
                "installation_observed" => ["installation_id", "install_channel", "first_run_observed"],
                "attribution_attached" => ["touch_id", "association"],
                _ => ["conversion_id", "conversion_kind"]
            };
            if (required.Any(name => !properties.ContainsKey(name)))
                return false;
            options["disable_skew_correction"] = true;
            payload = root;
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException) { return false; }
    }
    private static bool Version(string value) => value.Length is > 0 and <= 64 && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or '+');
}
