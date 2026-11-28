using System.Text;
using System.Text.Json;

namespace CoffeePeek.Shops.Infrastructure.Menu;

/// <summary>Combines streamed text while rejecting truncated, blocked and oversized completions.</summary>
internal static class GeminiCompletionReader
{
    private const int MaxCharacters = 1_048_576;

    public static async Task<string?> ReadAsync(HttpContent content, CancellationToken ct)
    {
        var text = new StringBuilder();
        string? finishReason = null;
        await using var stream = await content.ReadAsStreamAsync(ct);
        if (!string.Equals(content.Headers.ContentType?.MediaType, "text/event-stream", StringComparison.OrdinalIgnoreCase))
        {
            using var completion = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            Append(completion.RootElement);
        }
        else
        {
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var data = new StringBuilder();
            var received = 0;
            while (await reader.ReadLineAsync(ct) is { } line)
            {
                if (line.Length > MaxCharacters - received) throw new JsonException("Gemini response is too large.");
                received += line.Length;
                if (line.Length == 0)
                    Flush();
                else if (line.StartsWith("data:", StringComparison.Ordinal))
                {
                    if (data.Length > 0) data.Append('\n');
                    data.Append(line.AsSpan(5).TrimStart(' '));
                }
            }
            Flush();

            void Flush()
            {
                if (data.Length == 0) return;
                var frame = data.ToString();
                data.Clear();
                if (frame == "[DONE]") return;
                using var completion = JsonDocument.Parse(frame);
                Append(completion.RootElement);
            }
        }

        return finishReason == "STOP" && text.Length > 0 ? text.ToString() : null;

        void Append(JsonElement root)
        {
            if (root.TryGetProperty("error", out _) || root.TryGetProperty("promptFeedback", out var feedback) &&
                feedback.TryGetProperty("blockReason", out _))
                throw new JsonException("Gemini rejected the completion.");
            if (!root.TryGetProperty("candidates", out var candidates) || candidates.GetArrayLength() == 0)
                return; // Metadata-only frames are permitted; they cannot establish completion.
            if (candidates.GetArrayLength() != 1) throw new JsonException("Unexpected Gemini candidate count.");
            var candidate = candidates[0];
            if (candidate.TryGetProperty("index", out var index) && index.GetInt32() != 0)
                throw new JsonException("Unexpected Gemini candidate index.");
            if (candidate.TryGetProperty("content", out var body) && body.TryGetProperty("parts", out var parts))
            {
                foreach (var part in parts.EnumerateArray())
                {
                    if (part.TryGetProperty("thought", out var thought) && thought.ValueKind == JsonValueKind.True)
                        continue;
                    if (!part.TryGetProperty("text", out var value)) continue;
                    var chunk = value.GetString();
                    if (string.IsNullOrEmpty(chunk)) continue;
                    if (finishReason is not null) throw new JsonException("Text after Gemini completion.");
                    if (chunk.Length > MaxCharacters - text.Length) throw new JsonException("Gemini response is too large.");
                    text.Append(chunk);
                }
            }
            if (candidate.TryGetProperty("finishReason", out var reason))
                finishReason = reason.GetString();
        }
    }
}
