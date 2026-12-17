using CoffeePeek.Contract.Dtos.EditorialCollections;
namespace CoffeePeek.Shops.Application.Features.EditorialCollections;

public sealed record HideEditorialCollectionCommand(Guid ActorId, Guid CollectionId, EditorialCollectionTransitionRequest Request);
