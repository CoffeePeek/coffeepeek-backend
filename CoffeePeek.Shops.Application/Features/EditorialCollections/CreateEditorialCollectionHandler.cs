using CoffeePeek.Contract.Dtos.EditorialCollections;
namespace CoffeePeek.Shops.Application.Features.EditorialCollections;

public static class CreateEditorialCollectionHandler
{
    public static Task<EditorialCollectionAdminDto> Handle(CreateEditorialCollectionCommand command, IEditorialCollectionsStore collections, CancellationToken ct) =>
        collections.CreateAsync(command.ActorId, command.Request, ct);
}
