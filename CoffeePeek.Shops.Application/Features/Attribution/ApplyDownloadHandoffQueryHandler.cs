namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>Read-only adapter to the attribution handoff boundary.</summary>
public static class ApplyDownloadHandoffQueryHandler
{
    public static Task<string> Handle(ApplyDownloadHandoffQuery message, IAttributionStore store, CancellationToken ct) => store.ApplyDownloadHandoffAsync(message.Channel, message.Token, message.Destination, ct);
}
