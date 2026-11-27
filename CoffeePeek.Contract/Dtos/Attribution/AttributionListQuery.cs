using System.Text.Json.Serialization;

namespace CoffeePeek.Contract.Dtos.Attribution;

/// <summary>Version 1 attribution wire contract; see docs/ATTRIBUTION-CONTRACT.md.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AttributionListQuery(int Page = 1, int PageSize = 25, string? State = null, string? Source = null, string? Kind = null, Guid? CampaignId = null, Guid? PublisherAccountId = null);
