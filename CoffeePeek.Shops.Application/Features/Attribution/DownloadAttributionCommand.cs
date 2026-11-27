using CoffeePeek.Contract.Dtos.Attribution;
namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>Application message for the attribution-owned transaction.</summary>
public sealed record DownloadAttributionCommand(AttributionDownloadRequest Request, AttributionCall Call);
