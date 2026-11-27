using System.Text.Json.Serialization;

namespace CoffeePeek.Contract.Dtos.Attribution;

/// <summary>Version 1 attribution wire contract; see docs/ATTRIBUTION-CONTRACT.md.</summary>
public sealed record AttributionClaimDto(string Status, Guid TouchId, string Association, long AccountAttributionRevision);
