using CoffeePeek.Contract.Dtos.Attribution;
namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>The store owns the local transaction, evidence and event outbox commit.</summary>
public static class CreateLinkAttributionCommandHandler
{
    public static Task<AttributionResult<AttributionLinkDto>> Handle(CreateLinkAttributionCommand message, IAttributionStore store, CancellationToken ct) => store.CreateLinkAsync(message.Request, message.Call, ct);
}
