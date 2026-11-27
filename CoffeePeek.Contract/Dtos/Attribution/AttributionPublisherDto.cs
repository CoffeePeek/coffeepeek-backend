using System.Text.Json.Serialization;

namespace CoffeePeek.Contract.Dtos.Attribution;

/// <summary>Version 1 attribution wire contract; see docs/ATTRIBUTION-CONTRACT.md.</summary>
public sealed record AttributionPublisherDto(Guid Id, string Source, string Name, string? ProfileUrl, string State, long Revision, DateTimeOffset CreatedAtUtc);
