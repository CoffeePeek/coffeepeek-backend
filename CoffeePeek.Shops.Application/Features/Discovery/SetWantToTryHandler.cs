namespace CoffeePeek.Shops.Application.Features.Discovery;

public static class SetWantToTryHandler
{
    public static Task Handle(SetWantToTryCommand command, IWantToTryStore wantToTry, CancellationToken ct) =>
        wantToTry.SetAsync(command.UserId, command.Slug, command.Wanted, ct);
}
