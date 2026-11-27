using CoffeePeek.Contract.Dtos.Attribution;
namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>The store owns the local transaction, evidence and event outbox commit.</summary>
public static class CreateShareAttributionCommandHandler
{
    public static Task<AttributionResult<AttributionLinkDto>> Handle(CreateShareAttributionCommand message, IAttributionStore store, CancellationToken ct) => store.CreateShareAsync(message.Request, message.Call, ct);
}
