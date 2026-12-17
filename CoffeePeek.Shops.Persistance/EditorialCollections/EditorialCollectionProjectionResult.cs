using CoffeePeek.Contract.Dtos.Discovery;
using CoffeePeek.Contract.Dtos.EditorialCollections;
namespace CoffeePeek.Shops.Persistance.EditorialCollections;

internal sealed record EditorialCollectionProjectionResult(
    Dictionary<Guid, EditorialCollectionRevisionDto> Revisions, Dictionary<Guid, PublicAddress> Addresses, Dictionary<Guid, Photo?> Photos);
