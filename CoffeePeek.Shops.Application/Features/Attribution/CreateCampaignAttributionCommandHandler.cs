using CoffeePeek.Contract.Dtos.Attribution;
namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>The store owns the local transaction, evidence and event outbox commit.</summary>
public static class CreateCampaignAttributionCommandHandler
{
    public static Task<AttributionResult<AttributionCampaignDto>> Handle(CreateCampaignAttributionCommand message, IAttributionStore store, CancellationToken ct) => store.CreateCampaignAsync(message.Request, message.Call, ct);
}
