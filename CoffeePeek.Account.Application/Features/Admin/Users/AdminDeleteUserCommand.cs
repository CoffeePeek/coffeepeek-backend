using System.Net;
using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Contract.Events.Account;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shared.Domain.Interfaces.Persistance;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Response;
using Microsoft.Extensions.Options;

namespace CoffeePeek.Account.Application.Features.Admin.Users;

public record AdminDeleteUserCommand(Guid TargetUserId, Guid ActorUserId);

public static class AdminDeleteUserHandler
{
    public static async Task<(Response<bool>, AccountDeletionRequestedV1?)> Handle(
        AdminDeleteUserCommand command,
        IUserRepository userRepository,
        IUnitOfWork unitOfWork,
        ISessionTerminationNotifier sessionTerminationNotifier,
        IRevokedUserStore revokedUserStore,
        IOptions<JWTOptions> jwtOptions,
        TimeProvider timeProvider,
        CancellationToken ct)
    {
        // Self-targeting also covers "last admin": acting on another admin implies at least two exist.
        if (command.ActorUserId == command.TargetUserId)
            return (Response<bool>.Error(HttpStatusCode.BadRequest, "Admins cannot delete their own account."), null);

        var user = await userRepository.GetById(command.TargetUserId, ct);
        if (user is null)
            return (Response<bool>.Error("User not found"), null);

        user.RevokeAllSessions();

        await userRepository.Delete(user, ct);
        // Wolverine commits after the handler; finish network calls before SaveChanges acquires the address lock.
        await revokedUserStore.RevokeAccessTokensAsync(user.Id, jwtOptions.Value, ct);
        await sessionTerminationNotifier.NotifyForceLogoutAsync(user.Id, SessionTerminationReasons.UserDeleted, ct);
        await unitOfWork.SaveChangesAsync(ct);

        // Same event as a self-service deletion, committed with it through the outbox, so other services clean up too.
        var @event = new AccountDeletionRequestedV1(Guid.NewGuid(), user.Id, timeProvider.GetUtcNow().UtcDateTime);

        return (Response<bool>.Success(true), @event);
    }
}
