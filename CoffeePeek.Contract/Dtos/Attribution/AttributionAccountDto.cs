using System.Text.Json.Serialization;

namespace CoffeePeek.Contract.Dtos.Attribution;

/// <summary>Version 1 attribution wire contract; see docs/ATTRIBUTION-CONTRACT.md.</summary>
public sealed record AttributionAccountDto(Guid UserId, DateTimeOffset CreatedAtUtc, bool AnalyticsEnabled, string PreferenceRevision);
