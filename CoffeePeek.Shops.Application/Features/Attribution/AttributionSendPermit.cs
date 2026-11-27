namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>Fresh local permission fence and actual HTTP attempt number (starts at one).</summary>
public sealed record AttributionSendPermit(Guid[] EventIds, int Attempt);
