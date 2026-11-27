using System.Text.Json.Serialization;

namespace CoffeePeek.Contract.Dtos.Attribution;

/// <summary>Version 1 attribution wire contract; see docs/ATTRIBUTION-CONTRACT.md.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AttributionInstallationRequest([property: JsonRequired] int ContractVersion, [property: JsonRequired] Guid InstallationId, string Platform, string InstallChannel, [property: JsonRequired] bool FirstRunObserved, AttributionClientContext Context, string? Receipt = null, DateTimeOffset? ReportedStoreInstallStartedAtUtc = null);
