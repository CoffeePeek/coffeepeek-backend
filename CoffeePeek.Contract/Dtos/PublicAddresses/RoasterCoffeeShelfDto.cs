namespace CoffeePeek.Contract.Dtos.PublicAddresses;

public sealed record RoasterCoffeeShelfDto(int TotalAvailableCount, int InitialLimit, int PageSize,
    bool HasMore, DateTime? UpdatedAtUtc, string ShelfVersion, RoasterShelfBagDto[] Items,
    RoasterShelfBagDto[] PreviewItems);
