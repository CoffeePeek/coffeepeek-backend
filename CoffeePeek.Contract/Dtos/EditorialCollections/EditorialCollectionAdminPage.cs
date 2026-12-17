namespace CoffeePeek.Contract.Dtos.EditorialCollections;

public sealed class EditorialCollectionAdminPage
{
    public EditorialCollectionAdminSummary[] Items { get; init; } = [];
    public int TotalItems { get; init; }
    public int CurrentPage { get; init; }
    public int PageSize { get; init; }
    public int TotalPages { get; init; }
}
