using System.Text.Json.Serialization;

namespace CoffeePeek.Account.Application.Features.Auth.RegisterUser;

public record RegisterUserCommand(
    string UserName,
    string Email,
    string Password,
    bool? AnalyticsEnabled = null,
    bool? NewsletterConsent = null)
{
    [JsonIgnore]
    public string DeviceName { get; init; } = string.Empty;

    [JsonIgnore]
    public string IpAddress { get; init; } = "unknown";
}
