using CoffeePeek.Contract.Dtos.Attribution;
namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>The store owns the local transaction, evidence and event outbox commit.</summary>
public static class ClaimAttributionCommandHandler
{
    public static Task<AttributionResult<AttributionClaimDto>> Handle(ClaimAttributionCommand message, IAttributionStore store, CancellationToken ct) => store.ClaimAsync(message.Request, message.Call, ct);
}
