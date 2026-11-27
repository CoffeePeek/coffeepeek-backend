using System.Text.Json.Serialization;

namespace CoffeePeek.Contract.Dtos.Attribution;

/// <summary>Version 1 attribution wire contract; see docs/ATTRIBUTION-CONTRACT.md.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AttributionEntryDto(string Kind, string? Code = null, string? LandingPath = null, AttributionUtmDto? Utm = null, string? ReferrerOrigin = null, string? HandoffToken = null, string? Transport = null);
