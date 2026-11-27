using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Contract.Events.Account;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Response;

namespace CoffeePeek.Account.Application.Features.User.SelectUsername;

public static class SelectUsernameHandler
{
    public static async Task<(UpdateEntityResponse<string>, UserNameChangedEvent?)> Handle(
        SelectUsernameCommand command, IUserRepository repository, IQueryUserRepository names,
        IUnitOfWork unitOfWork, CancellationToken ct)
    {
        var user = await repository.GetById(command.UserId, ct)
            ?? throw new NotFoundException("User not found");
        user.EnsureCanAuthenticate();
        var selected = Username.Create(command.Username);
        var previous = user.Username;
        var required = user.UsernameSelectionRequired;
        // A lost-response retry of the chosen value has no second write or event.
        if (!required)
        {
            user.SelectUsername(selected);
            return (UpdateEntityResponse<string>.Success(selected.Value), null);
        }
        if (previous != selected && !await names.IsUsernameUnique(selected.Value, ct))
            throw new ConflictException("Username already exists.", "USERNAME_TAKEN");
        user.SelectUsername(selected);
        await repository.Update(user, ct);
        await unitOfWork.SaveChangesAsync(ct);
        var changed = previous == selected ? null : new UserNameChangedEvent
        {
            UserId = user.Id, NewUserName = selected.Value, ChangedAt = DateTime.UtcNow
        };
        return (UpdateEntityResponse<string>.Success(selected.Value), changed);
    }
}
