using System.Text.Json.Serialization;

namespace CoffeePeek.Contract.Dtos.Attribution;

/// <summary>Version 1 attribution wire contract; see docs/ATTRIBUTION-CONTRACT.md.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AttributionCreateLinkRequest(string Title, AttributionDestinationDto Destination, string Source, string Medium, string Placement, Guid? PublisherAccountId = null, Guid? CampaignId = null, DateTimeOffset? ExpiresAtUtc = null);
