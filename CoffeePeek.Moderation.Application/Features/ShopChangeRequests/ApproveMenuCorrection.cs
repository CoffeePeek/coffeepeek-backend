using System.Text.Json.Serialization;

namespace CoffeePeek.Moderation.Application.Features.ShopChangeRequests;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ApproveMenuCorrection(string MenuReviewToken, MenuPriceEdit[] Prices);
