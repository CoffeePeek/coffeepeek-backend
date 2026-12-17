using System.Text.Json.Serialization;

namespace CoffeePeek.Moderation.Application.Features.ShopChangeRequests;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record MenuPriceEdit(string Slug, decimal Price);
