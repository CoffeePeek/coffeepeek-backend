using System.Text.Json.Serialization;

namespace CoffeePeek.Account.Application.Features.User.UpdateUserProfile.UpdateDetails;

/// <summary>An omitted or null field keeps its value; a blank string clears it.</summary>
public record UpdateProfileDetailsCommand(
    [property: JsonIgnore] Guid UserId,
    string? City = null,
    string? Instagram = null,
    string? Threads = null,
    [property: JsonPropertyName("tiktok")] string? TikTok = null);
