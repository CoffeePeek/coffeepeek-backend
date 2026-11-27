using System.Text.Json.Serialization;

namespace CoffeePeek.Contract.Dtos.Attribution;

/// <summary>Version 1 attribution wire contract; see docs/ATTRIBUTION-CONTRACT.md.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AttributionDestinationDto(string Kind, string? Catalog = null, string? EntityType = null, string? Slug = null, Guid? Id = null, string? PublicSlug = null);
