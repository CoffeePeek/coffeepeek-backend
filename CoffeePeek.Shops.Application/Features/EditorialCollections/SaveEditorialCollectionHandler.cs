using CoffeePeek.Contract.Dtos.EditorialCollections;
namespace CoffeePeek.Shops.Application.Features.EditorialCollections;

public static class SaveEditorialCollectionHandler
{
    public static Task<EditorialCollectionAdminDto> Handle(SaveEditorialCollectionCommand command, IEditorialCollectionsStore collections, CancellationToken ct) =>
        collections.SaveAsync(command.ActorId, command.CollectionId, command.Request, ct);
}
