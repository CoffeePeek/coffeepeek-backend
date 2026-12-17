using CoffeePeek.Shared.Kernel.Exceptions;
namespace CoffeePeek.Shops.Application.Features.EditorialCollections;

public sealed class EditorialCollectionException(string message, int statusCode, string errorCode,
    long? currentRevision = null) : BaseException(message, errorCode, statusCode)
{
    public long? CurrentRevision { get; } = currentRevision;
}
