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
using Wolverine;

namespace CoffeePeek.Moderation.Application.Features.ShopChangeRequests;
public static class DecideShopChangeRequestHandler
{
    public static async Task<(Response, object?)> Handle(
        DecideShopChangeRequestCommand command,
        IShopChangeRequestRepository repository,
        IModerationAuditLogRepository auditRepository,
        IMessageBus bus,
        CancellationToken ct)
    {
        var request = await repository.GetByIdAsync(command.RequestId, ct);
        if (request is null) return (Response.Error(404, "Change request not found."), null);

        if (request.Section == DomainSection.CoffeeShelf)
        {
            if (request.Status != DomainStatus.Pending || request.ReviewedAtUtc.HasValue)
                return (Response.Error(409, "This shelf suggestion has already been reviewed."), null);
            if (command.Status == ModerationStatus.Approved)
            {
                if (command.ModeratorUserId == request.SubmittedByUserId)
                    return (Response.Error(403, "Shelf approval requires a different reviewer."), null);
                var change = ShopChangeRequestPayload.Deserialize(request.PayloadJson).CoffeeShelf;
                if (change == null) return (Response.Error(400, "Shelf payload is missing."), null);
                request.BeginShelfReview(command.ModeratorUserId, DateTime.UtcNow);
                await ModerationAuditWriter.WriteAsync(auditRepository, ModerationAuditEntityType.ShopChangeRequest,
                    request.Id, $"{request.ShopId}:{request.Section}", ModerationAuditAction.Pending,
                    command.ModeratorUserId, "Awaiting shelf application", ct);
                return (new Response { IsSuccess = true, StatusCode = 202, Message = "Awaiting shelf application." },
                    new ApplyShopCoffeeShelfChangeV1(request.Id, request.ShopId, command.ModeratorUserId, change));
            }
        }

        if (request.Section == DomainSection.OwnerEditorial && command.Status == ModerationStatus.Approved
            && command.ModeratorUserId == request.SubmittedByUserId)
            return (Response.Error(403, "Editorial approval requires a different reviewer."), null);

        object? outbound = null;
        if (command.Status == ModerationStatus.Approved)
        {
            var now = DateTime.UtcNow;
            if (request.Approve(command.ModeratorUserId, now))
            {
                outbound = new ShopChangeRequestApprovedV1(
                    request.Id, request.ShopId, request.SubmittedByUserId,
                    (ShopChangeSection)request.Section,
                    ShopChangeRequestPayload.Deserialize(request.PayloadJson),
                    command.ModeratorUserId, now);
                await bus.PublishAsync(new ModerationDecisionChanged(Guid.NewGuid(), request.SubmittedByUserId,
                    ModerationSubmissionKind.ShopChange, request.Id, request.Status.ToString()));
                await ModerationAuditWriter.WriteAsync(
                    auditRepository, ModerationAuditEntityType.ShopChangeRequest, request.Id,
                    $"{request.ShopId}:{request.Section}", ModerationAuditAction.Approved,
                    command.ModeratorUserId, null, ct);
            }
        }
        else if (command.Status == ModerationStatus.Rejected)
        {
            request.Reject(command.ModeratorUserId, command.Comment ?? string.Empty, DateTime.UtcNow);
            await bus.PublishAsync(new ModerationDecisionChanged(Guid.NewGuid(), request.SubmittedByUserId,
                ModerationSubmissionKind.ShopChange, request.Id, request.Status.ToString()));
            await ModerationAuditWriter.WriteAsync(
                auditRepository, ModerationAuditEntityType.ShopChangeRequest, request.Id,
                $"{request.ShopId}:{request.Section}", ModerationAuditAction.Rejected,
                command.ModeratorUserId, command.Comment, ct);
        }
        else
        {
            return (Response.Error(400, "Status can only be Approved or Rejected."), null);
        }

        return (Response.Success(), outbound);
    }
}
