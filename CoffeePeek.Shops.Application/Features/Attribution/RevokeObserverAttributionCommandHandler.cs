using CoffeePeek.Contract.Dtos.Attribution;
namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>The store owns the local transaction, evidence and event outbox commit.</summary>
public static class RevokeObserverAttributionCommandHandler
{
    public static Task Handle(RevokeObserverAttributionCommand message, IAttributionStore store, CancellationToken ct) => store.RevokeObserverAsync(message.Token, ct);
}
