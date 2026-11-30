using CoffeePeek.Contract.Dtos.EditorialCollections;
namespace CoffeePeek.Shops.Application.Features.EditorialCollections;

public static class ShowEditorialCollectionHandler
{
    public static Task<EditorialCollectionAdminDto> Handle(ShowEditorialCollectionCommand command, IEditorialCollectionsStore collections, CancellationToken ct) =>
        collections.ShowAsync(command.ActorId, command.CollectionId, command.Request, ct);
}
