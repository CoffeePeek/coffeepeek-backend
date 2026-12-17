namespace CoffeePeek.Contract.Dtos.PublicAddresses;

public sealed record RoasterShelfBagDto(Guid Id, string Slug, string CanonicalPath, string Name,
    RoasterShelfBagImageDto Image, string? Subtitle, decimal MinPrice, string Currency, int? WeightGrams);
