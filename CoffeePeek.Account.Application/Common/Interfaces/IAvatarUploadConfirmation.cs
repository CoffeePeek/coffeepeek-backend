using CoffeePeek.Contract.Dtos.Avatars;

namespace CoffeePeek.Account.Application.Common.Interfaces;

public interface IAvatarUploadConfirmation
{
    Task<ConfirmedAvatarDto> ConfirmAsync(Guid ownerId, string storageKey, CancellationToken ct);
}
