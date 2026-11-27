using CoffeePeek.Contract.Dtos.Attribution;
namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>The store owns the local transaction, evidence and event outbox commit.</summary>
public static class PatchLinkAttributionCommandHandler
{
    public static Task<AttributionLinkDto> Handle(PatchLinkAttributionCommand message, IAttributionStore store, CancellationToken ct) => store.PatchLinkAsync(message.Id, message.Request, message.Revision, message.Actor, ct);
}
