using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate;

public sealed partial class CheckIn
{
    /// <summary>Replace ordinary gallery photos atomically, retaining Media identities and the separate bag card.</summary>
    public IReadOnlyList<CheckInPhoto> ReplaceGalleryPhotos(IReadOnlyList<CheckInPhoto> ordered)
    {
        EnsureNotDeleted();
        ArgumentNullException.ThrowIfNull(ordered);
        if (ordered.Count > BusinessConstants.MaxCheckInPhotos || ordered.Any(p => p == null || p.OwnerId != UserId
            || p.Id == DrinkPhotoId || p.Id == ShelfBagPhotoId
            || p.CanonicalCheckInId != Guid.Empty && p.CanonicalCheckInId != Id)
            || ordered.Select(p => p.Id).Distinct().Count() != ordered.Count
            || ordered.Select(p => p.StorageKey).Distinct(StringComparer.Ordinal).Count() != ordered.Count)
            throw new DomainException("Gallery photos must be distinct, owned by this author and limited to five.");
        var existing = _shopPhotos.Where(p => p.Id != DrinkPhotoId && p.Id != ShelfBagPhotoId).OrderBy(p => p.SortIndex).ToArray();
        if (ordered.Any(p => _shopPhotos.Any(old => old.Id == p.Id && !ReferenceEquals(old, p))
            || _shopPhotos.Any(old => old.Id != p.Id && old.StorageKey == p.StorageKey)))
            throw new DomainException("Gallery photo identity cannot be replaced or shared.");
        if (existing.Select(p => p.Id).SequenceEqual(ordered.Select(p => p.Id))
            && (ordered.Count != 0 || DrinkPhotoId == null)) return [];

        var keptIds = ordered.Select(p => p.Id).ToHashSet();
        var removed = existing.Where(p => !keptIds.Contains(p.Id)).ToList();
        if (ordered.Count == 0 && DrinkPhotoId is { } drinkId)
        {
            removed.AddRange(_shopPhotos.Where(p => p.Id == drinkId));
            DrinkPhotoId = null;
        }
        _shopPhotos.RemoveAll(p => removed.Contains(p));
        for (var index = 0; index < ordered.Count; index++)
        {
            var photo = ordered[index];
            photo.AttachTo(Id);
            photo.MoveTo(index);
            if (!_shopPhotos.Contains(photo)) _shopPhotos.Add(photo);
        }
        ContentRevision++;
        ResetModeration();
        Touch();
        return removed;
    }
}
