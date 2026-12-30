using System.Text.Json;
using System.Text.RegularExpressions;

namespace CoffeePeek.Shops.Infrastructure.Menu;

/// <summary>Extracts machine-readable codes from a Gemini error. The upstream message can contain credentials and is never returned.</summary>
internal static partial class GeminiErrorReason
{
    public static string? Read(string body, string apiKey)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            // A streaming endpoint can wrap its error in an array.
            if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0)
                root = root[0];
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("error", out var error) ||
                error.ValueKind != JsonValueKind.Object)
                return null;

            var codes = new List<string>();
            Add(error, "status", CodePattern());
            if (Text(error, "message")?.Contains("unable to process input image", StringComparison.OrdinalIgnoreCase) == true)
                codes.Add("INPUT_IMAGE_REJECTED");
            foreach (var detail in Items(error, "details"))
            {
                Add(detail, "reason", CodePattern());
                foreach (var violation in Items(detail, "fieldViolations"))
                    Add(violation, "field", FieldPattern());
            }
            return codes.Count == 0 ? null : string.Join(", ", codes.Distinct().Take(4));

            void Add(JsonElement element, string name, Regex allowed)
            {
                if (Text(element, name) is { } value && allowed.IsMatch(value) &&
                    !value.Contains(apiKey, StringComparison.OrdinalIgnoreCase))
                    codes.Add(value);
            }
        }
        catch (JsonException)
        {
            return null; // A relay can answer with plain text or HTML.
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static JsonElement[] Items(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.Array ? [.. value.EnumerateArray()] : [];

    [GeneratedRegex(@"\A[A-Z][A-Z0-9_]{0,63}\z")]
    private static partial Regex CodePattern();

    // For example contents[0].parts[0].inline_data.mime_type.
    [GeneratedRegex(@"\A[a-z][a-zA-Z_]{0,63}(\[\d{1,3}\])?(\.[a-z][a-zA-Z_]{0,63}(\[\d{1,3}\])?){0,7}\z")]
    private static partial Regex FieldPattern();
}
