namespace CoffeePeek.Contract.Dtos.PublicAddresses;

public sealed record RoasterShelfBagImageDto(string Presentation, string? CutoutUrl, string? FallbackUrl,
    double? AspectRatio);
