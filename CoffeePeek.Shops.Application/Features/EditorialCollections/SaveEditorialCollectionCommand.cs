using CoffeePeek.Contract.Dtos.EditorialCollections;
namespace CoffeePeek.Shops.Application.Features.EditorialCollections;

public sealed record SaveEditorialCollectionCommand(Guid ActorId, Guid CollectionId, SaveEditorialCollectionRequest Request);
