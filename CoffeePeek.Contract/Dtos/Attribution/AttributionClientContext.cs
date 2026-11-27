using System.Text.Json.Serialization;

namespace CoffeePeek.Contract.Dtos.Attribution;

/// <summary>Version 1 attribution wire contract; see docs/ATTRIBUTION-CONTRACT.md.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AttributionClientContext(string Platform, string AppVersion, string Environment, string PermissionBasis, string PermissionPolicyVersion, string SdkDistinctId, string? SessionId = null, AttributionDeviceDto? Device = null);
