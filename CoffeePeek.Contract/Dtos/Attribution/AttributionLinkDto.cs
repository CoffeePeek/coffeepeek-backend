using System.Text.Json.Serialization;

namespace CoffeePeek.Contract.Dtos.Attribution;

/// <summary>Version 1 attribution wire contract; see docs/ATTRIBUTION-CONTRACT.md.</summary>
public sealed record AttributionLinkDto(Guid Id, string Code, string PublicUrl, string Kind, string Title, AttributionDestinationDto Destination, string CanonicalPath, AttributionSourceDto SourceSnapshot, Guid? ShareId, string State, bool TrackingEnabled, DateTimeOffset CreatedAtUtc, DateTimeOffset? ExpiresAtUtc, long Revision, [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] Guid? OwnerUserId = null);
