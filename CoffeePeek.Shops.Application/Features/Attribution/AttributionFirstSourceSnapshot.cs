using CoffeePeek.Contract.Dtos.Attribution;
namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>Minimal first-known source; no observer, SDK identity, receipt, touch or private business ID.</summary>
public sealed record AttributionFirstSourceSnapshot(AttributionSourceDto Source, DateTimeOffset ObservedAtUtc, string Method);
