namespace CoffeePeek.Account.Application.Features.User.SelectUsername;

public sealed record SelectUsernameCommand(Guid UserId, string Username);
