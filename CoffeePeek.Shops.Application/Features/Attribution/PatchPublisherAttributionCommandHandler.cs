using CoffeePeek.Contract.Dtos.Attribution;
namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>The store owns the local transaction, evidence and event outbox commit.</summary>
public static class PatchPublisherAttributionCommandHandler
{
    public static Task<AttributionPublisherDto> Handle(PatchPublisherAttributionCommand message, IAttributionStore store, CancellationToken ct) => store.PatchPublisherAsync(message.Id, message.Request, message.Revision, message.Actor, ct);
}
