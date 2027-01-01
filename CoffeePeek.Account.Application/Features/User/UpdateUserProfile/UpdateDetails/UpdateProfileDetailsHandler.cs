using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Response;

namespace CoffeePeek.Account.Application.Features.User.UpdateUserProfile.UpdateDetails;

public static class UpdateProfileDetailsHandler
{
    public static async Task<UpdateEntityResponse<ProfileDetailsResponse>> Handle(
        UpdateProfileDetailsCommand command,
        IUserRepository userRepository,
        IUnitOfWork unitOfWork,
        CancellationToken ct)
    {
        var user = await userRepository.GetById(command.UserId, ct) ?? throw new NotFoundException("User not found");

        // The user is tracked. IUserRepository.Update would rewrite every column and undo a concurrent statistics change.
        user.UpdateDetails(command.City, command.Instagram, command.Threads, command.Telegram);
        await unitOfWork.SaveChangesAsync(ct);

        return UpdateEntityResponse<ProfileDetailsResponse>.Success(
            new(user.City, user.Instagram, user.Threads, user.Telegram), "Profile updated successfully");
    }
}
