using System.Text.Json.Serialization;

namespace CoffeePeek.Contract.Dtos.Attribution;

/// <summary>Version 1 attribution wire contract; see docs/ATTRIBUTION-CONTRACT.md.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AttributionTouchRequest([property: JsonRequired] int ContractVersion, [property: JsonRequired] Guid ObservationId, AttributionEntryDto Entry, AttributionClientContext Context);
