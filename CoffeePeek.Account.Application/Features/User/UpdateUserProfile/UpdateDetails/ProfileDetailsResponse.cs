using System.Text.Json.Serialization;

namespace CoffeePeek.Account.Application.Features.User.UpdateUserProfile.UpdateDetails;

public record ProfileDetailsResponse(
    string? City,
    string? Instagram,
    string? Threads,
    [property: JsonPropertyName("tiktok")] string? TikTok);
