using System.Net;
using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Account.Application.Common.Options;
using CoffeePeek.Account.Domain.Entities.AccountDeletionRequestAggregate;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Contract.Events.Account;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Response;
using Microsoft.Extensions.Options;

namespace CoffeePeek.Account.Application.Features.User.DeleteUser;

public static class ConfirmAccountDeletionHandler
{
    public static async Task<(Response<AccountDeletionRequestResponse>, AccountDeletionRequestedV1?)> Handle(
        ConfirmAccountDeletionCommand command,
        IAccountDeletionRequestRepository deletionRequestRepository,
        IAccountDeletionTokenService tokenService,
        IUserRepository userRepository,
        IRevokedUserStore revokedUserStore,
        ISessionTerminationNotifier sessionTerminationNotifier,
        IOptions<JWTOptions> jwtOptions,
        TimeProvider timeProvider,
        IUnitOfWork unitOfWork,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(command.Token))
            return (Response<AccountDeletionRequestResponse>.Error(
                HttpStatusCode.BadRequest,
                "Confirmation token is required."), null);

        var tokenHash = tokenService.Hash(command.Token);
        var request = await deletionRequestRepository.GetByTokenHash(tokenHash, ct);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;

        // The request is deleted together with the user. The receipt answers a repeat; the event was already published.
        if (request is null && await deletionRequestRepository.GetReceipt(tokenHash, nowUtc, ct) is { } receipt)
            return (Response<AccountDeletionRequestResponse>.Success(new AccountDeletionRequestResponse(receipt.RequestId,
                AccountDeletionRequestStatus.Processing, receipt.RequestExpiresAtUtc, receipt.ResendAvailableAtUtc)), null);

        if (request is null)
            return (Response<AccountDeletionRequestResponse>.Error(
                HttpStatusCode.NotFound,
                "Account deletion request not found."), null);

        if (request.Status == AccountDeletionRequestStatus.Cancelled)
            return (Response<AccountDeletionRequestResponse>.Error(
                HttpStatusCode.Conflict,
                "Account deletion request was cancelled."), null);

        if (request.Status == AccountDeletionRequestStatus.PendingConfirmation &&
            nowUtc > request.ExpiresAtUtc)
            return (Response<AccountDeletionRequestResponse>.Error(
                HttpStatusCode.Gone,
                "Deletion confirmation token has expired."), null);

        if (request.Status != AccountDeletionRequestStatus.PendingConfirmation)
        {
            await revokedUserStore.RevokeAccessTokensAsync(request.UserId, jwtOptions.Value, ct);
            return (Response<AccountDeletionRequestResponse>.Success(ToResponse(request)), null);
        }

        AccountDeletionRequest.ValidateReason(command.Reason, command.OtherReason);

        var user = await userRepository.GetById(request.UserId, ct);
        if (user is null)
            return (Response<AccountDeletionRequestResponse>.Error(
                HttpStatusCode.NotFound,
                "User not found."), null);

        request.Confirm(command.Reason, command.OtherReason, nowUtc);
        user.RevokeAllSessions();
        await userRepository.Delete(user, ct);
        await deletionRequestRepository.AddReceipt(new AccountDeletionReceipt(request, nowUtc), nowUtc, ct);
        // Wolverine commits after the handler; finish network calls before SaveChanges acquires the address lock.
        await revokedUserStore.RevokeAccessTokensAsync(user.Id, jwtOptions.Value, ct);
        await sessionTerminationNotifier.NotifyForceLogoutAsync(
            user.Id,
            SessionTerminationReasons.UserDeleted,
            ct);
        await unitOfWork.SaveChangesAsync(ct);

        var @event = new AccountDeletionRequestedV1(
            request.Id,
            request.UserId,
            request.RequestedAtUtc);

        return (Response<AccountDeletionRequestResponse>.Success(ToResponse(request)), @event);
    }

    private static AccountDeletionRequestResponse ToResponse(AccountDeletionRequest request) =>
        new(request.Id, request.Status, request.ExpiresAtUtc, request.ResendAvailableAtUtc);
}
