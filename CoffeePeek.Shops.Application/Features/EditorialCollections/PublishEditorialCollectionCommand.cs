using CoffeePeek.Contract.Dtos.EditorialCollections;
namespace CoffeePeek.Shops.Application.Features.EditorialCollections;

public sealed record PublishEditorialCollectionCommand(Guid ActorId, Guid CollectionId, PublishEditorialCollectionRequest Request);
