using CoffeePeek.Contract.Dtos.Discovery;
using CoffeePeek.Contract.Dtos.EditorialCollections;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Options;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.EditorialCollectionAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Queries;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CoffeePeek.Shops.Persistance.EditorialCollections;

internal sealed class EditorialCollectionProjection(ShopsDbContext db, IOptions<MediaPublicUrlOptions>? media)
{
    internal async Task<EditorialCollectionProjectionResult> ReadAsync(EditorialCollectionRevision[] revisions,
        IReadOnlyDictionary<Guid, string> slugs, bool admin, CancellationToken ct)
    {
        var ids = revisions.SelectMany(r => r.Items.Select(i => i.ShopId)).Distinct().ToArray();
        var shops = await db.Shops.AsNoTracking().Where(s => ids.Contains(s.Id))
            .Include(s => s.ShopPhotos).Include(s => s.Schedules).ThenInclude(s => s.Intervals)
            .AsSplitQuery().ToDictionaryAsync(s => s.Id, ct);
        var cityIds = shops.Values.Where(s => s.Location != null).Select(s => (Guid?)s.Location.CityId)
            .Concat(revisions.Select(r => r.CityId)).Where(i => i.HasValue).Select(i => i!.Value).Distinct().ToArray();
        var cities = await db.Cities.AsNoTracking().Where(c => cityIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var counts = await CheckInEligibility.Public(db).Where(c => c.ShopId != null && ids.Contains(c.ShopId.Value))
            .GroupBy(c => c.ShopId!.Value).Select(g => new { Id = g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Id, g => g.Count, ct);
        var ratings = await CheckInEligibility.LatestRatings(db).Where(c => c.ShopId != null && ids.Contains(c.ShopId.Value))
            .GroupBy(c => c.ShopId!.Value).Select(g => new { Id = g.Key, Rating = g.Average(c => (c.Rating!.Place + c.Rating.Coffee + c.Rating.Service) / 3m) })
            .ToDictionaryAsync(g => g.Id, g => (decimal?)Math.Round(g.Rating, 2), ct);
        var now = DateTime.UtcNow;
        var mapped = revisions.ToDictionary(r => r.Id, r => {
            var items = r.Items.OrderBy(i => i.Position).Select(i => Item(i, r.CityId, shops, cities, counts, ratings, now)).ToArray();
            return new EditorialCollectionRevisionDto { Id = r.Id, Number = r.Number, TitleRu = r.TitleRu, TitleBe = r.TitleBe,
                DescriptionRu = r.DescriptionRu, DescriptionBe = r.DescriptionBe, Scope = r.Scope, CityId = r.CityId,
                CityName = r.CityId is { } city ? cities.GetValueOrDefault(city) : null, SortOrder = r.SortOrder,
                Cover = Cover(r, slugs.GetValueOrDefault(r.CollectionId) ?? "", admin),
                Items = admin ? items : items.Where(i => i.Available).ToArray(), VisibleShopCount = items.Count(i => i.Available),
                TotalShopCount = items.Length, CreatedAtUtc = r.CreatedAtUtc };
        });
        return new(mapped, shops.Values.Where(s => s.PublicSlug != null).ToDictionary(s => s.Id, s => new PublicAddress {
            Slug = s.PublicSlug!, Revision = s.SlugRevision, CanonicalPath = "/coffee-shops/" + s.PublicSlug }), shops.Values.ToDictionary(s => s.Id, s => ShopPhotoDto(
                s.ShopPhotos.OrderBy(p => p.SortIndex).ThenBy(p => p.Id).FirstOrDefault()?.StorageKey)));
    }

    private EditorialCollectionItemDto Item(EditorialCollectionRevisionItem item, Guid? cityId,
        Dictionary<Guid, CoffeeShop> shops, Dictionary<Guid, string> cities, Dictionary<Guid, int> counts,
        Dictionary<Guid, decimal?> ratings, DateTime now)
    {
        shops.TryGetValue(item.ShopId, out var shop);
        var reason = shop == null ? "Deleted" : shop.IsHidden ? "Hidden" : shop.PublicSlug == null ? "NotPublic"
            : shop.Status == CoffeeShopStatus.PermanentlyClosed ? "PermanentlyClosed"
            : shop.Status != CoffeeShopStatus.Active ? "TemporarilyClosed"
            : cityId.HasValue && shop.Location?.CityId != cityId ? "CityChanged" : null;
        return new() { ShopId = item.ShopId, Slug = shop?.PublicSlug, Name = shop?.Name ?? "Кофейня недоступна",
            Address = shop?.Location?.Address, CityId = shop?.Location?.CityId,
            CityName = shop?.Location is { } location ? cities.GetValueOrDefault(location.CityId) : null,
            Available = reason == null, UnavailableReason = reason,
            CoverUrl = ShopPhoto(shop?.ShopPhotos.OrderBy(p => p.SortIndex).ThenBy(p => p.Id).FirstOrDefault()?.StorageKey),
            Rating = ratings.GetValueOrDefault(item.ShopId), CheckInCount = counts.GetValueOrDefault(item.ShopId),
            IsOpen = shop?.IsOpenAtUtc(now), NoteRu = item.NoteRu, NoteBe = item.NoteBe };
    }

    private string? ShopPhoto(string? key) => string.IsNullOrEmpty(key) || media == null ? null :
        MediaStorageUrlBuilder.BuildPublicUrl(media.Value.PublicEndpoint, media.Value.ShopBucketName, key);

    private Photo? ShopPhotoDto(string? key)
    {
        var url = ShopPhoto(key);
        return url == null || media == null ? null : new() { FullUrl = url,
            Urls = CoffeePeek.Contract.Dtos.PhotoUrlsDto.Create(media.Value.PublicEndpoint,
                media.Value.ImageProxyEndpoint, media.Value.ShopBucketName, key!) };
    }

    private static EditorialCollectionCoverDto? Cover(EditorialCollectionRevision revision, string slug, bool admin)
    {
        if (revision.CoverPhotoId is not { } photo) return null;
        var prefix = admin ? $"/api/admin/editorial-collections/{revision.CollectionId}/cover/{photo}"
            : $"/api/v1/editorial-collections/{slug}/cover/{photo}";
        return new() { PhotoId = photo, Url = prefix + "?variant=card", ThumbnailUrl = prefix + "?variant=thumbnail",
            SourceUrl = admin ? prefix + "?variant=source" : null };
    }
}
