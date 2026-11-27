using CoffeePeek.Contract.Dtos.Attribution;
namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>The store owns the local transaction, evidence and event outbox commit.</summary>
public static class InstallationAttributionCommandHandler
{
    public static Task<AttributionResult<AttributionInstallationDto>> Handle(InstallationAttributionCommand message, IAttributionStore store, CancellationToken ct) => store.InstallationAsync(message.Request, message.Call, ct);
}
