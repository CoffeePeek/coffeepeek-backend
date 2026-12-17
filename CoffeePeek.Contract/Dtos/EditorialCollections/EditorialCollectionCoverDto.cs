namespace CoffeePeek.Contract.Dtos.EditorialCollections;

public sealed class EditorialCollectionCoverDto
{
    public Guid PhotoId { get; init; }
    public string Url { get; init; } = "";
    public string ThumbnailUrl { get; init; } = "";
    public string? SourceUrl { get; init; }
}
