using System.Text.Json.Serialization;

namespace CoffeePeek.Contract.Dtos.Attribution;

/// <summary>Version 1 attribution wire contract; see docs/ATTRIBUTION-CONTRACT.md.</summary>
public sealed record AttributionSourceDto(string Source, string Medium, Guid? CampaignId, Guid? PublisherAccountId, string? Placement);
