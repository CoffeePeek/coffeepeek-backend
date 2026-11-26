using System.Text.Json.Serialization;

namespace CoffeePeek.Contract.Dtos.Notifications;

/// <summary>The public city slug for new-shop notifications; an explicit null clears the selection.</summary>
public sealed record SetNotificationCityRequest([property: JsonRequired] string? CitySlug);
