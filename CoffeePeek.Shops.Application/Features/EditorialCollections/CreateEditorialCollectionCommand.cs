using CoffeePeek.Contract.Dtos.EditorialCollections;
namespace CoffeePeek.Shops.Application.Features.EditorialCollections;

public sealed record CreateEditorialCollectionCommand(Guid ActorId, CreateEditorialCollectionRequest Request);
