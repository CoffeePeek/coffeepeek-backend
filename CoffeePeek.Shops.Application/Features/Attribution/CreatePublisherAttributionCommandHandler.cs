using CoffeePeek.Contract.Dtos.Attribution;
namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>The store owns the local transaction, evidence and event outbox commit.</summary>
public static class CreatePublisherAttributionCommandHandler
{
    public static Task<AttributionResult<AttributionPublisherDto>> Handle(CreatePublisherAttributionCommand message, IAttributionStore store, CancellationToken ct) => store.CreatePublisherAsync(message.Request, message.Call, ct);
}
