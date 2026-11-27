using CoffeePeek.Contract.Dtos.Attribution;
namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>The store owns the local transaction, evidence and event outbox commit.</summary>
public static class DownloadAttributionCommandHandler
{
    public static Task<AttributionResult<AttributionDownloadDto>> Handle(DownloadAttributionCommand message, IAttributionStore store, CancellationToken ct) => store.DownloadAsync(message.Request, message.Call, ct);
}
