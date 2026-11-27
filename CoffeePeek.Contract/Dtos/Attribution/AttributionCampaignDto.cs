using System.Text.Json.Serialization;

namespace CoffeePeek.Contract.Dtos.Attribution;

/// <summary>Version 1 attribution wire contract; see docs/ATTRIBUTION-CONTRACT.md.</summary>
public sealed record AttributionCampaignDto(Guid Id, string Code, string Name, string State, long Revision, DateTimeOffset CreatedAtUtc);
