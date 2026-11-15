using System.ComponentModel.DataAnnotations;

namespace CoffeePeek.Shared.Kernel.Options;

public sealed class GeminiOptions
{
    public string ApiKey { get; set; } = string.Empty;
    public string Model { get; set; } = "gemini-3.8-flash";
    [Url]
    public string BaseUrl { get; set; } = "https://generativelanguage.googleapis.com/v1beta";
    [Range(30, 180)]
    public int TimeoutSeconds { get; set; } = 90;
    // Compatibility with the existing CoffeePeek relay. Prefer the API-key header for direct calls.
    public bool UseApiKeyQueryParameter { get; set; }
}
