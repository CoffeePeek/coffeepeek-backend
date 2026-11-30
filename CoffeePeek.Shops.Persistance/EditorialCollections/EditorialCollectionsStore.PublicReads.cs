using CoffeePeek.Contract.Dtos.Discovery;
using CoffeePeek.Contract.Dtos.EditorialCollections;
using CoffeePeek.Shops.Application.Features.EditorialCollections;
using CoffeePeek.Shops.Domain.Aggregates.EditorialCollectionAggregate;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.EditorialCollections;

public sealed partial class EditorialCollectionsStore
{
    public async Task<EditorialCollectionPage> ListPublicAsync(string? citySlug, bool includeGlobal, string? cursor,
        int limit, string locale, CancellationToken ct)
    {
        PageSize(limit); Locale(locale);
        if (citySlug?.Length > 100) throw new EditorialCollectionException("Invalid city.", 400, "INVALID_CITY");
        Guid? cityId = null;
        if (!string.IsNullOrWhiteSpace(citySlug))
        {
            cityId = await db.Cities.AsNoTracking().Where(c => c.PublicSlug == citySlug).Select(c => (Guid?)c.Id).SingleOrDefaultAsync(ct);
            if (cityId == null) throw new EditorialCollectionException("City not found.", 400, "INVALID_CITY");
        }
        var context = $"feed:{citySlug}:{includeGlobal}:{locale}";
        var offset = EditorialCollectionCursor.Decode(cursor, context);
        var shops = AvailableShops();
        var matching = from root in db.EditorialCollections.AsNoTracking()
            join revision in db.EditorialCollectionRevisions.AsNoTracking() on root.PublishedRevisionId equals (Guid?)revision.Id
            where root.Status == "Published" && (cityId == null ? revision.Scope == "Global"
                : revision.CityId == cityId || includeGlobal && revision.Scope == "Global")
            where revision.Items.Any(i => shops.Any(s => s.Id == i.ShopId && (revision.CityId == null || s.Location.CityId == revision.CityId)))
            orderby revision.SortOrder, revision.Scope == "City" ? 0 : 1, root.Id
            select root;
        var roots = await matching.Skip(offset).Take(limit + 1).ToArrayAsync(ct);
        var selected = roots.Take(limit).ToArray();
        var ids = selected.Select(r => r.PublishedRevisionId!.Value).ToArray();
        var revisions = await db.EditorialCollectionRevisions.AsNoTracking().Include(r => r.Items).AsSplitQuery().Where(r => ids.Contains(r.Id)).ToArrayAsync(ct);
        var mapped = await new EditorialCollectionProjection(db, media).ReadAsync(revisions, selected.ToDictionary(r => r.Id, r => r.Slug), false, ct);
        return new() { Items = selected.Select(r => PublicSummary(r, mapped.Revisions[r.PublishedRevisionId!.Value], locale)).ToArray(),
            NextCursor = roots.Length > limit ? EditorialCollectionCursor.Encode(offset + limit, context) : null };
    }

    public async Task<EditorialCollectionPublicDetail?> GetPublicAsync(string slug, int limit, string locale, CancellationToken ct)
    {
        PageSize(limit); Locale(locale);
        var root = await PublicRootAsync(slug, ct);
        if (root == null) return null;
        var revision = await RevisionAsync(root.PublishedRevisionId!.Value, ct);
        var mapped = await new EditorialCollectionProjection(db, media).ReadAsync([revision], new Dictionary<Guid, string> { [root.Id] = slug }, false, ct);
        var view = mapped.Revisions[revision.Id];
        var summary = PublicSummary(root, view, locale);
        return new() { Id = summary.Id, Slug = slug, CanonicalPath = summary.CanonicalPath, Title = summary.Title,
            Description = summary.Description, Scope = summary.Scope, CityId = summary.CityId, CityName = summary.CityName,
            SortOrder = summary.SortOrder, Cover = summary.Cover, VisibleShopCount = view.VisibleShopCount,
            PublishedRevisionId = revision.Id, PublishedAtUtc = root.PublishedAtUtc!.Value,
            Items = view.Items.Take(limit).Select(i => PublicItem(i, mapped, locale)).ToArray(),
            NextCursor = view.Items.Length > limit ? EditorialCollectionCursor.Encode(limit, $"items:{revision.Id}:{locale}") : null };
    }

    public async Task<EditorialCollectionPublicItemsPage?> PublicItemsAsync(string slug, string? cursor, int limit, string locale, CancellationToken ct)
    {
        PageSize(limit); Locale(locale);
        var root = await PublicRootAsync(slug, ct);
        if (root == null) return null;
        var revision = await RevisionAsync(root.PublishedRevisionId!.Value, ct);
        var context = $"items:{revision.Id}:{locale}";
        var offset = EditorialCollectionCursor.Decode(cursor, context);
        var mapped = await new EditorialCollectionProjection(db, media).ReadAsync([revision], new Dictionary<Guid, string> { [root.Id] = slug }, false, ct);
        var items = mapped.Revisions[revision.Id].Items;
        return new() { Items = items.Skip(offset).Take(limit).Select(i => PublicItem(i, mapped, locale)).ToArray(),
            NextCursor = items.Length > offset + limit ? EditorialCollectionCursor.Encode(offset + limit, context) : null };
    }

    private Task<EditorialCollection?> PublicRootAsync(string slug, CancellationToken ct) =>
        db.EditorialCollections.AsNoTracking().SingleOrDefaultAsync(c => c.Slug == slug && c.Status == "Published" && c.PublishedRevisionId != null, ct);

    private static EditorialCollectionSummary PublicSummary(EditorialCollection row, EditorialCollectionRevisionDto revision, string locale) => new() {
        Id = row.Id, Slug = row.Slug, CanonicalPath = "/picks/" + row.Slug,
        Title = locale == "be" ? revision.TitleBe ?? revision.TitleRu : revision.TitleRu,
        Description = locale == "be" ? revision.DescriptionBe ?? revision.DescriptionRu : revision.DescriptionRu,
        Scope = revision.Scope, CityId = revision.CityId, CityName = revision.CityName, SortOrder = revision.SortOrder,
        Cover = revision.Cover, VisibleShopCount = revision.VisibleShopCount,
        PublishedRevisionId = row.PublishedRevisionId!.Value, PublishedAtUtc = row.PublishedAtUtc!.Value };

    private static EditorialCollectionPublicItem PublicItem(EditorialCollectionItemDto item, EditorialCollectionProjectionResult projection, string locale) => new() {
        ShopId = item.ShopId, Address = projection.Addresses[item.ShopId], Name = item.Name,
        CoverPhoto = projection.Photos.GetValueOrDefault(item.ShopId),
        Rating = item.Rating, CheckInCount = item.CheckInCount, IsOpen = item.IsOpen,
        CityName = item.CityName, StreetAddress = item.Address, Note = locale == "be" ? item.NoteBe ?? item.NoteRu : item.NoteRu };
}
