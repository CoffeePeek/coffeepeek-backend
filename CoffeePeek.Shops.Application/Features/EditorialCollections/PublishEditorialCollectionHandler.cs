using CoffeePeek.Contract.Dtos.EditorialCollections;
namespace CoffeePeek.Shops.Application.Features.EditorialCollections;

public static class PublishEditorialCollectionHandler
{
    public static Task<EditorialCollectionAdminDto> Handle(PublishEditorialCollectionCommand command, IEditorialCollectionsStore collections, CancellationToken ct) =>
        collections.PublishAsync(command.ActorId, command.CollectionId, command.Request, ct);
}
