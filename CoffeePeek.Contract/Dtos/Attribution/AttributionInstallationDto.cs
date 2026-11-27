using System.Text.Json.Serialization;

namespace CoffeePeek.Contract.Dtos.Attribution;

/// <summary>Version 1 attribution wire contract; see docs/ATTRIBUTION-CONTRACT.md.</summary>
public sealed record AttributionInstallationDto(Guid InstallationObservationId, DateTimeOffset ObservedAtUtc, bool FirstRunObserved, string AttributionStatus);
