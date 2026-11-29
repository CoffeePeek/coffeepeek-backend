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
public static class CreateShopChangeRequestHandler
{
    public static async Task<(Response<ShopChangeRequestDto>, ModerationSubmissionCreated?)> Handle(
        CreateShopChangeRequestCommand command,
        IShopChangeRequestRepository repository,
        IUnitOfWork unitOfWork,
        IMenuDrinkCatalog drinks,
        CancellationToken ct)
    {
        string json;
        try
        {
            var definitions = command.Section == ShopChangeSection.Menu ? await drinks.GetActiveAsync(ct) : null;
            json = ShopChangeRequestPayload.Serialize(command.Section, command.Payload, definitions);
        }
        catch (Exception ex) when (ex is ArgumentException or DomainException)
        {
            return (Response<ShopChangeRequestDto>.Error(HttpStatusCode.BadRequest, ex.Message), null);
        }

        var request = ShopChangeRequest.Create(command.ShopId, command.UserId, (DomainSection)command.Section, json);
        repository.Add(request);
        await unitOfWork.SaveChangesAsync(ct);
        return (Response<ShopChangeRequestDto>.Success(ShopChangeRequestPayload.Map(request)),
            new ModerationSubmissionCreated(ModerationSubmissionKind.ShopChange, request.Id, command.UserId,
                command.Section.ToString(), command.ShopId));
    }
}
