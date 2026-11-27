using System.Text.Json.Serialization;

namespace CoffeePeek.Contract.Dtos.Attribution;

/// <summary>Version 1 attribution wire contract; see docs/ATTRIBUTION-CONTRACT.md.</summary>
public sealed record AttributionTouchDto(Guid TouchId, Guid? ClickId, Guid? LinkId, Guid? ShareId, DateTimeOffset ObservedAtUtc, AttributionSourceDto SourceSnapshot, string Method, string Receipt, DateTimeOffset ReceiptExpiresAtUtc, string ObserverToken, DateTimeOffset ObserverTokenExpiresAtUtc);
