using CoffeePeek.Moderation.Application.Features.Admin.Audit;
using CoffeePeek.Moderation.Domain.Aggregates;
using CoffeePeek.Moderation.Domain.Entities;
using CoffeePeek.Contract.Events.Moderation;
using CoffeePeek.Contract.Events.Shops;
using CoffeePeek.Moderation.Domain.Aggregates.ShopChangeRequestAggregate;
using CoffeePeek.Shared.Kernel;
using Wolverine;

namespace CoffeePeek.Moderation.Infrastructure.Consumers;

public static class ShopCoffeeShelfChangeResultHandler
{
    public static async Task Handle(ShopCoffeeShelfChangeResultV1 result,
        IShopChangeRequestRepository repository, IModerationAuditLogRepository auditRepository,
        IUnitOfWork unitOfWork, IMessageBus bus, CancellationToken ct)
    {
        var request = await repository.GetByIdAsync(result.RequestId, ct);
        if (request is null || request.ShopId != result.ShopId ||
            !request.CompleteShelfReview(result.ReviewerId, result.RejectionReason, result.CompletedAtUtc))
            return;

        var action = result.RejectionReason is null ? ModerationAuditAction.Approved : ModerationAuditAction.Rejected;
        await ModerationAuditWriter.WriteAsync(auditRepository, ModerationAuditEntityType.ShopChangeRequest,
            request.Id, $"{request.ShopId}:{request.Section}", action, result.ReviewerId, result.RejectionReason, ct);
        await unitOfWork.SaveChangesAsync(ct);
        await bus.PublishAsync(new ModerationDecisionChanged(Guid.NewGuid(), request.SubmittedByUserId,
            ModerationSubmissionKind.ShopChange, request.Id, request.Status.ToString()));
    }
}
