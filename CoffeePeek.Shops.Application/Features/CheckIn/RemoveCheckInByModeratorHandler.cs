using CoffeePeek.Contract.Events;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate;
using Wolverine;

namespace CoffeePeek.Shops.Application.Features.CheckIn;

public static class RemoveCheckInByModeratorHandler
{
    public static async Task<Response> Handle(RemoveCheckInByModeratorCommand command,
        IQueryCheckInRepository repository, IUnitOfWork unitOfWork, IMessageBus bus, CancellationToken ct)
    {
        var checkIn = await repository.GetTrackedByIdAsync(command.Id, ct);
        if (checkIn == null || checkIn.Visibility != CheckInVisibility.Public)
            throw new NotFoundException("Чекин не найден.");

        if (checkIn.DeletedAtUtc == null && checkIn.ContentRevision != command.ExpectedRevision)
            throw new ConflictException("Чекин изменился. Обновите список и повторите удаление.");

        if (!checkIn.DeleteByModerator(command.ModeratorId, command.Reason))
            return Response.Success();

        await bus.PublishAsync(CheckInMapping.ScoreChange(checkIn));
        await bus.PublishAsync(new CheckInPhotosDeletedEvent(checkIn.Id, checkIn.UserId, checkIn.DeletedAtUtc!.Value));
        await bus.PublishAsync(new CheckInCacheInvalidationRequested(checkIn.Id, checkIn.ShopId, checkIn.UserId));
        await unitOfWork.SaveChangesAsync(ct);
        return Response.Success();
    }
}
