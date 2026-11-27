using CoffeePeek.Contract.Dtos.Attribution;
namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>The store owns the local transaction, evidence and event outbox commit.</summary>
public static class PatchCampaignAttributionCommandHandler
{
    public static Task<AttributionCampaignDto> Handle(PatchCampaignAttributionCommand message, IAttributionStore store, CancellationToken ct) => store.PatchCampaignAsync(message.Id, message.Request, message.Revision, message.Actor, ct);
}
