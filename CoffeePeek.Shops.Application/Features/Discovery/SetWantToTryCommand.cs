namespace CoffeePeek.Shops.Application.Features.Discovery;

public sealed record SetWantToTryCommand(Guid UserId, string Slug, bool Wanted);
