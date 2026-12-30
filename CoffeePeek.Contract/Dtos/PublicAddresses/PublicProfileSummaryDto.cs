namespace CoffeePeek.Contract.Dtos.PublicAddresses;

public sealed record PublicProfileSummaryDto(PublicAddressMetadata Address, string? AvatarUrl)
{
    public Guid AuthorId { get; init; }
    public string? UserName { get; init; }
}
