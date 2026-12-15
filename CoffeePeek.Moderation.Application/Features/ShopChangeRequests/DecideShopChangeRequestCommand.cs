using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Contract.Events.Moderation;
using CoffeePeek.Contract.Enums;
using CoffeePeek.Moderation.Application.Features.Admin.Audit;
using CoffeePeek.Moderation.Domain.Aggregates;
using CoffeePeek.Moderation.Domain.Aggregates.ShopChangeRequestAggregate;
using CoffeePeek.Moderation.Domain.Entities;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Response;
using DomainSection = CoffeePeek.Moderation.Domain.Aggregates.ShopChangeRequestAggregate.ShopChangeSection;
using DomainStatus = CoffeePeek.Moderation.Domain.Common.Enums.ModerationStatus;
using ShopChangeSection = CoffeePeek.Contract.Enums.ShopChangeSection;

namespace CoffeePeek.Moderation.Application.Features.ShopChangeRequests;
public record DecideShopChangeRequestCommand(
    Guid RequestId,
    [property: JsonConverter(typeof(JsonStringEnumConverter))] ModerationStatus Status,
    string? Comment,
    [property: JsonIgnore] Guid ModeratorUserId)
{
    [JsonIgnore] public ApproveMenuCorrection? MenuCorrection { get; init; }
    [JsonIgnore] public IReadOnlyList<CoffeePeek.Contract.Dtos.Menu.CoffeeDrinkDefinitionDto>? ActiveDrinks { get; init; }
}
