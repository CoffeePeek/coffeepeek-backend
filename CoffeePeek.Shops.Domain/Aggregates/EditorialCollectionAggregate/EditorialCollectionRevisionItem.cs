namespace CoffeePeek.Shops.Domain.Aggregates.EditorialCollectionAggregate;
public sealed class EditorialCollectionRevisionItem
{
    public Guid RevisionId { get; private set; }
    public Guid ShopId { get; private set; }
    public int Position { get; private set; }
    public string? NoteRu { get; private set; }
    public string? NoteBe { get; private set; }
    private EditorialCollectionRevisionItem() { }
    public EditorialCollectionRevisionItem(Guid revisionId, Guid shopId, int position, string? noteRu, string? noteBe)
    { RevisionId = revisionId; ShopId = shopId; Position = position; NoteRu = noteRu; NoteBe = noteBe; }
}
