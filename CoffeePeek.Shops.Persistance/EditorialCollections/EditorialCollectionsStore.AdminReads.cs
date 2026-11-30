using CoffeePeek.Contract.Dtos.EditorialCollections;
using CoffeePeek.Shops.Application.Features.EditorialCollections;
using CoffeePeek.Shops.Domain.Aggregates.EditorialCollectionAggregate;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.EditorialCollections;

public sealed partial class EditorialCollectionsStore
{
    public async Task<EditorialCollectionAdminDto?> GetAdminAsync(Guid id, CancellationToken ct)
    {
        var row = await db.EditorialCollections.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct);
        return row == null ? null : await AdminDtoAsync(row, ct);
    }

    private async Task<EditorialCollectionAdminDto> AdminDtoAsync(EditorialCollection row, CancellationToken ct)
    {
        var ids = new[] { row.DraftRevisionId, row.PublishedRevisionId }.Where(i => i.HasValue).Select(i => i!.Value).ToArray();
        var revisions = await db.EditorialCollectionRevisions.AsNoTracking().Where(r => ids.Contains(r.Id)).Include(r => r.Items).AsSplitQuery().ToArrayAsync(ct);
        var projection = await new EditorialCollectionProjection(db, media).ReadAsync(revisions, new Dictionary<Guid, string> { [row.Id] = row.Slug }, true, ct);
        return new() { Id = row.Id, Slug = row.Slug, Status = row.Status, Revision = row.Revision,
            DraftRevisionId = row.DraftRevisionId!.Value, PublishedRevisionId = row.PublishedRevisionId,
            HasUnpublishedChanges = row.PublishedRevisionId != null && row.DraftRevisionId != row.PublishedRevisionId,
            CreatedAtUtc = row.CreatedAtUtc, UpdatedAtUtc = row.UpdatedAtUtc, UpdatedBy = row.UpdatedBy,
            Draft = projection.Revisions[row.DraftRevisionId.Value], Published = row.PublishedRevisionId is { } published ? projection.Revisions[published] : null };
    }

    public async Task<EditorialCollectionAdminPage> ListAdminAsync(string? query, string? status, string? scope,
        Guid? cityId, int page, int pageSize, CancellationToken ct)
    {
        PageSize(pageSize, 100);
        if (page < 1 || page > 10000 || query?.Length > 200 || status is not (null or "Draft" or "Published" or "Hidden")
            || scope is not (null or "City" or "Global"))
            throw new EditorialCollectionException("Invalid administrative filters.", 400, "INVALID_FILTER");
        var roots = db.EditorialCollections.AsNoTracking().Where(c => status == null || c.Status == status);
        var q = query?.Trim().ToLowerInvariant();
        roots = roots.Where(c => db.EditorialCollectionRevisions.Any(r => r.Id == c.DraftRevisionId
            && (scope == null || r.Scope == scope) && (cityId == null || r.CityId == cityId)
            && (q == null || q == "" || r.TitleRu.ToLower().Contains(q) || (r.TitleBe != null && r.TitleBe.ToLower().Contains(q)))));
        var total = await roots.CountAsync(ct);
        var rows = await roots.OrderByDescending(c => c.UpdatedAtUtc).ThenBy(c => c.Id).Skip((page - 1) * pageSize).Take(pageSize).ToArrayAsync(ct);
        var revisionIds = rows.Select(c => c.DraftRevisionId!.Value).ToArray();
        var revisions = await db.EditorialCollectionRevisions.AsNoTracking().Where(r => revisionIds.Contains(r.Id)).Include(r => r.Items).AsSplitQuery().ToArrayAsync(ct);
        var mapped = await new EditorialCollectionProjection(db, media).ReadAsync(revisions, rows.ToDictionary(c => c.Id, c => c.Slug), true, ct);
        return new() { TotalItems = total, CurrentPage = page, PageSize = pageSize, TotalPages = (total + pageSize - 1) / pageSize,
            Items = rows.Select(c => AdminSummary(c, mapped.Revisions[c.DraftRevisionId!.Value])).ToArray() };
    }

    private static EditorialCollectionAdminSummary AdminSummary(EditorialCollection row, EditorialCollectionRevisionDto draft) => new() {
        Id = row.Id, Slug = row.Slug, Status = row.Status, Revision = row.Revision, DraftRevisionId = draft.Id,
        PublishedRevisionId = row.PublishedRevisionId, HasUnpublishedChanges = row.PublishedRevisionId != null && row.PublishedRevisionId != draft.Id,
        TitleRu = draft.TitleRu, TitleBe = draft.TitleBe, Scope = draft.Scope, CityId = draft.CityId, CityName = draft.CityName,
        SortOrder = draft.SortOrder, Cover = draft.Cover, VisibleShopCount = draft.VisibleShopCount, TotalShopCount = draft.TotalShopCount,
        CreatedAtUtc = row.CreatedAtUtc, UpdatedAtUtc = row.UpdatedAtUtc, UpdatedBy = row.UpdatedBy };

    public async Task<EditorialCollectionRevisionDto?> PreviewAsync(Guid id, Guid? revisionId, CancellationToken ct)
    {
        var root = await db.EditorialCollections.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct);
        if (root == null) return null;
        var target = revisionId ?? root.DraftRevisionId;
        var revision = await db.EditorialCollectionRevisions.AsNoTracking().Include(r => r.Items)
            .SingleOrDefaultAsync(r => r.Id == target && r.CollectionId == id, ct);
        if (revision == null) return null;
        var mapped = await new EditorialCollectionProjection(db, media).ReadAsync([revision], new Dictionary<Guid, string> { [id] = root.Slug }, true, ct);
        return mapped.Revisions[revision.Id];
    }

    public async Task<EditorialCollectionHistoryDto[]> HistoryAsync(Guid id, CancellationToken ct) =>
        await db.EditorialCollectionAudits.AsNoTracking().Where(a => a.CollectionId == id).OrderByDescending(a => a.CreatedAtUtc).ThenByDescending(a => a.Id)
            .Select(a => new EditorialCollectionHistoryDto { Id = a.Id, Action = a.Action, ActorId = a.ActorId, ActorName = null,
                CreatedAtUtc = a.CreatedAtUtc, Revision = a.Revision, FromRevisionId = a.FromRevisionId, ToRevisionId = a.ToRevisionId }).ToArrayAsync(ct);

    public async Task<EditorialCollectionShopOptionsPage> ShopOptionsAsync(string? query, Guid? cityId, string? cursor, int limit, CancellationToken ct)
    {
        PageSize(limit);
        if (query?.Length > 200) throw new EditorialCollectionException("Search query is too long.", 400, "INVALID_FILTER");
        var q = query?.Trim().ToLowerInvariant() ?? "";
        var offset = EditorialCollectionCursor.Decode(cursor, $"options:{cityId}:{q}");
        var candidates = AvailableShops().Where(s => (cityId == null || s.Location.CityId == cityId)
            && (q == "" || s.Name.ToLower().Contains(q) || s.Location.Address.ToLower().Contains(q)));
        var rows = await candidates.OrderBy(s => s.Name).ThenBy(s => s.Id).Skip(offset).Take(limit + 1)
            .Select(s => new { s.Id, s.Name, s.PublicSlug, CityId = s.Location.CityId, s.Location.Address }).ToArrayAsync(ct);
        var cityIds = rows.Select(s => s.CityId).Distinct().ToArray();
        var cities = await db.Cities.AsNoTracking().Where(c => cityIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        return new() { Items = rows.Take(limit).Select(s => new EditorialCollectionShopOption { ShopId = s.Id, Slug = s.PublicSlug!,
            Name = s.Name, Address = s.Address, CityId = s.CityId, CityName = cities.GetValueOrDefault(s.CityId) }).ToArray(),
            NextCursor = rows.Length > limit ? EditorialCollectionCursor.Encode(offset + limit, $"options:{cityId}:{q}") : null };
    }
}
