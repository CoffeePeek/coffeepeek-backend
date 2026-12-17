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
using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.Shared.Kernel.Exceptions;
using DomainSection = CoffeePeek.Moderation.Domain.Aggregates.ShopChangeRequestAggregate.ShopChangeSection;
using DomainStatus = CoffeePeek.Moderation.Domain.Common.Enums.ModerationStatus;
using ShopChangeSection = CoffeePeek.Contract.Enums.ShopChangeSection;

namespace CoffeePeek.Moderation.Application.Features.ShopChangeRequests;
public static class UpdateShopChangeRequestHandler
{
    public static async Task<Response<ShopChangeRequestDto>> Handle(
        UpdateShopChangeRequestCommand command,
        IShopChangeRequestRepository repository,
        IUnitOfWork unitOfWork,
        IMenuDrinkCatalog drinks,
        CancellationToken ct)
    {
        var request = await repository.GetByIdAsync(command.RequestId, ct);
        if (request is null) return Response<ShopChangeRequestDto>.Error(HttpStatusCode.NotFound, "Change request not found.");
        if (request.Status != DomainStatus.Pending)
            return Response<ShopChangeRequestDto>.Error(HttpStatusCode.Conflict,
                "Only pending change requests can be modified or decided.");

        if (request.Section == DomainSection.CoffeeShelf || command.Section == ShopChangeSection.CoffeeShelf)
            return Response<ShopChangeRequestDto>.Error(HttpStatusCode.Conflict,
                "Shelf suggestions are immutable. Reject the old suggestion and submit a new one.");

        if (request.Section == DomainSection.OwnerEditorial || command.Section == ShopChangeSection.OwnerEditorial)
            return Response<ShopChangeRequestDto>.Error(HttpStatusCode.Conflict,
                "Owner editorial proposals are immutable. Reject the old proposal and submit a new one.");

        if (request.Section == DomainSection.CoffeeShelf || command.Section == ShopChangeSection.CoffeeShelf)
            return Response<ShopChangeRequestDto>.Error(HttpStatusCode.Conflict,
                "Shelf suggestions are immutable. Reject the old suggestion and submit a new one.");

        string json;
        try
        {
            var definitions = command.Section == ShopChangeSection.Menu ? await drinks.GetActiveAsync(ct) : null;
            json = ShopChangeRequestPayload.Serialize(command.Section, command.Payload, definitions);
        }
        catch (Exception ex) when (ex is ArgumentException or DomainException)
        {
            return Response<ShopChangeRequestDto>.Error(HttpStatusCode.BadRequest, ex.Message);
        }

        request.Edit((DomainSection)command.Section, json);
        await unitOfWork.SaveChangesAsync(ct);
        return Response<ShopChangeRequestDto>.Success(ShopChangeRequestPayload.Map(request));
    }
}
