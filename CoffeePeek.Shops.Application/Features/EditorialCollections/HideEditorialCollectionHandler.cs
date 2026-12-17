using CoffeePeek.Contract.Dtos.EditorialCollections;
namespace CoffeePeek.Shops.Application.Features.EditorialCollections;

public static class HideEditorialCollectionHandler
{
    public static Task<EditorialCollectionAdminDto> Handle(HideEditorialCollectionCommand command, IEditorialCollectionsStore collections, CancellationToken ct) =>
        collections.HideAsync(command.ActorId, command.CollectionId, command.Request, ct);
}
