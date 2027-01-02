using System.Text.RegularExpressions;

namespace CoffeePeek.Account.Domain.Entities.UserAggregate;

/// <summary>Normalizes the public profile fields. A blank value means the field is cleared.</summary>
internal static partial class ProfileDetails
{
    internal static string? City(string value, Dictionary<string, string[]> errors)
    {
        var city = value.Trim();
        if (city.Length == 0) return null;
        if (city.Length > BusinessConstants.MaxProfileCityLength || !CityPattern().IsMatch(city))
            errors["city"] = [$"Use a city name of up to {BusinessConstants.MaxProfileCityLength} characters, without links."];
        return city;
    }

    internal static string? SocialName(string field, string value, Dictionary<string, string[]> errors) =>
        Name(field, value, SocialNamePattern(), $"Use a username of up to {BusinessConstants.MaxSocialNameLength} Latin letters, digits, dots and underscores, without a link.", errors);

    internal static string? TelegramName(string value, Dictionary<string, string[]> errors) =>
        Name("telegram", value, TelegramNamePattern(), $"Use a username of 4 to {BusinessConstants.MaxTelegramNameLength} Latin letters, digits and underscores that starts with a letter, without a link.", errors);

    private static string? Name(string field, string value, Regex pattern, string error, Dictionary<string, string[]> errors)
    {
        var name = value.Trim();
        if (name.StartsWith('@')) name = name[1..];
        else if (name.Length == 0) return null;
        if (!pattern.IsMatch(name)) errors[field] = [error];
        return name;
    }

    // "Санкт-Петербург", "St. John's", "6 Октября": letters are required, "/" and "@" of links are not accepted.
    [GeneratedRegex(@"^(?=.*\p{L})[\p{L}\p{M}\p{Nd} .,'’()\-]+\z")]
    private static partial Regex CityPattern();

    [GeneratedRegex(@"^[A-Za-z0-9._]{1,30}\z")]
    private static partial Regex SocialNamePattern();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]{3,31}\z")]
    private static partial Regex TelegramNamePattern();
}
