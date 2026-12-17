namespace CoffeePeek.Contract.Dtos.PublicAddresses;

public sealed record RoasterCoffeeShelfPageDto(RoasterShelfBagDto[] Items, RoasterShelfBagDto[] PreviewItems,
    int TotalAvailableCount, int Offset, int Limit, bool HasMore, string ShelfVersion, DateTime? UpdatedAtUtc);
