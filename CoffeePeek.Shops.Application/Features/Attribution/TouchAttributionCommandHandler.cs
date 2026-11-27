using CoffeePeek.Contract.Dtos.Attribution;
namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>The store owns the local transaction, evidence and event outbox commit.</summary>
public static class TouchAttributionCommandHandler
{
    public static Task<AttributionResult<AttributionTouchDto>> Handle(TouchAttributionCommand message, IAttributionStore store, CancellationToken ct) => store.TouchAsync(message.Request, message.Call, ct);
}
