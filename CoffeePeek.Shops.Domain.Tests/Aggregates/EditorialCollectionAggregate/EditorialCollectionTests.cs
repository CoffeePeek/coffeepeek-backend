using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Domain.Aggregates.EditorialCollectionAggregate;
namespace CoffeePeek.Shops.Domain.Tests.Aggregates.EditorialCollectionAggregate;

public sealed class EditorialCollectionTests
{
    private readonly Guid actor = Guid.NewGuid();

    [Fact]
    public void SavedEditsAndShowKeepThePublishedSnapshotAndStableSlug()
    {
        var row = EditorialCollection.Create(Guid.NewGuid(), actor);
        var first = Revision(row.Id, 1, "First");
        row.SaveDraft(first, actor);
        row.Publish(first.Id, actor);
        var originalSlug = row.Slug;
        var edited = Revision(row.Id, 2, "Edited");
        row.SaveDraft(edited, Guid.NewGuid());
        row.Hide(actor);
        row.Show(actor);
        Assert.Equal(first.Id, row.PublishedRevisionId);
        Assert.Equal(edited.Id, row.DraftRevisionId);
        Assert.Equal("First", first.TitleRu);
        Assert.Equal("Published", row.Status);
        Assert.Equal(originalSlug, row.Slug);
        Assert.Equal(5, row.Revision);
    }

    [Fact]
    public void DelayedPublishCannotPublishAnEarlierSavedDraft()
    {
        var row = EditorialCollection.Create(Guid.NewGuid(), actor);
        var old = Revision(row.Id, 1, "Old");
        row.SaveDraft(old, actor);
        row.SaveDraft(Revision(row.Id, 2, "New"), actor);
        Assert.Throws<DomainException>(() => row.Publish(old.Id, actor));
        Assert.Null(row.PublishedRevisionId);
        Assert.Equal("Draft", row.Status);
    }

    [Fact]
    public void RevisionsPreserveExplicitOrderAndNotes()
    {
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        var document = EditorialCollectionRevision.Create(Guid.NewGuid(), 1, actor, "Places", null, null, null,
            "Global", null, 100, null, null, null, null, ids.Select((id, i) => (id, (string?)$" Note {i} ", (string?)null)));
        Assert.Equal(ids, document.Items.OrderBy(i => i.Position).Select(i => i.ShopId));
        Assert.Equal("Note 1", document.Items[1].NoteRu);
        Assert.Equal(3, document.Items.Select(i => i.Position).Distinct().Count());
    }

    [Fact]
    public void DuplicateShopsAndOversizedCompositionAreRejected()
    {
        var id = Guid.NewGuid();
        Assert.Throws<DomainException>(() => CreateItems([id, id]));
        Assert.Throws<DomainException>(() => CreateItems(Enumerable.Range(0, 51).Select(_ => Guid.NewGuid())));
    }

    [Theory]
    [InlineData("City", false)]
    [InlineData("Global", true)]
    [InlineData("Other", false)]
    public void ScopeAndCityMustAgree(string scope, bool city)
    {
        Assert.Throws<DomainException>(() => EditorialCollectionRevision.Create(Guid.NewGuid(), 1, actor,
            "Places", null, null, null, scope, city ? Guid.NewGuid() : null, 100, null, null, null, null, []));
    }

    [Fact]
    public void DraftCanOmitCoverAndShopsButCannotBePublished()
    {
        var row = EditorialCollection.Create(Guid.NewGuid(), actor);
        var draft = EditorialCollectionRevision.Create(row.Id, 1, actor, "Places", null, null, null,
            "Global", null, 100, null, null, null, null, []);
        row.SaveDraft(draft, actor);
        Assert.Throws<DomainException>(() => row.Publish(draft.Id, actor));
        Assert.Null(row.PublishedRevisionId);
    }

    [Fact]
    public void ForeignRevisionCannotReplaceTheDraft()
    {
        var row = EditorialCollection.Create(Guid.NewGuid(), actor);
        Assert.Throws<DomainException>(() => row.SaveDraft(Revision(Guid.NewGuid(), 1, "Foreign"), actor));
        Assert.Null(row.DraftRevisionId);
        Assert.Equal(0, row.Revision);
    }

    [Fact]
    public void UnpublishedCollectionCannotBeShownOrHidden()
    {
        var row = EditorialCollection.Create(Guid.NewGuid(), actor);
        Assert.Throws<DomainException>(() => row.Show(actor));
        Assert.Throws<DomainException>(() => row.Hide(actor));
    }

    [Fact]
    public void SavedDocumentsAndRevisionHistoryExposeReadOnlyCollections()
    {
        var row = EditorialCollection.Create(Guid.NewGuid(), actor);
        var revision = Revision(row.Id, 1, "Immutable");
        row.SaveDraft(revision, actor);
        row.Publish(revision.Id, actor);
        Assert.Throws<NotSupportedException>(() => ((ICollection<EditorialCollectionRevisionItem>)revision.Items).Clear());
        Assert.Throws<NotSupportedException>(() => ((ICollection<EditorialCollectionRevision>)row.Revisions).Clear());
        Assert.Single(revision.Items);
        Assert.Single(row.Revisions);
    }

    [Fact]
    public void PartialOrInvalidCoverMetadataIsRejected()
    {
        Assert.Throws<DomainException>(() => EditorialCollectionRevision.Create(Guid.NewGuid(), 1, actor,
            "Places", null, null, null, "Global", null, 100, Guid.NewGuid(), null, "image/jpeg", 100, []));
        Assert.Throws<DomainException>(() => EditorialCollectionRevision.Create(Guid.NewGuid(), 1, actor,
            "Places", null, null, null, "Global", null, 100, null, "unowned.jpg", null, null, []));
    }

    private EditorialCollectionRevision CreateItems(IEnumerable<Guid> items) => EditorialCollectionRevision.Create(
        Guid.NewGuid(), 1, actor, "Places", null, null, null, "Global", null, 100, null, null, null, null,
        items.Select(id => (id, (string?)null, (string?)null)));

    private EditorialCollectionRevision Revision(Guid id, long number, string title) => EditorialCollectionRevision.Create(
        id, number, actor, title, null, null, null, "Global", null, 100, Guid.NewGuid(),
        "editorial-covers/sealed/photo/card.jpg", "image/jpeg", 100, [(Guid.NewGuid(), null, null)]);
}
