namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>Read-only handoff validation for a configured store redirect.</summary>
public sealed record ApplyDownloadHandoffQuery(string Channel, string Token, string Destination);
