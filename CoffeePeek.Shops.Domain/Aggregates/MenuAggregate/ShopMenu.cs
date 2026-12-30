using CoffeePeek.Shared.Domain.Entities;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using FluentResults;

namespace CoffeePeek.Shops.Domain.Aggregates.MenuAggregate;

/// <summary>
/// <see cref="IAuditableEntity.UpdatedAtUtc"/> is the public menu date: it moves only when drinks, prices,
/// availability or photos really change, never on an identical save or when OCR is queued, fails or finds nothing new.
/// </summary>
public sealed class ShopMenu : Entity<Guid>, IContentTimestamped
{
    public Guid CoffeeShopId { get; private set; }
    public Guid? UpdatedByUserId { get; private set; }
    public string Currency { get; private set; } = BusinessConstants.DefaultMenuCurrency;
    public MenuParseStatus ParseStatus { get; private set; } = MenuParseStatus.None;
    public string? ParseError { get; private set; }
    public PriceRange? SuggestedPriceRange { get; private set; }
    public string? UnmatchedJson { get; private set; }
    public long InputRevision { get; private set; }
    public Guid? ActiveOcrJobId { get; private set; }

    private Guid[]? _orderedDrinkIds;
    public IReadOnlyList<Guid> OrderedDrinkIds => Array.AsReadOnly(_orderedDrinkIds ?? []);

    private readonly List<ShopMenuItem> _items = [];
    public IReadOnlyCollection<ShopMenuItem> Items => _items.AsReadOnly();

    private readonly List<ShopMenuPhoto> _photos = [];
    public IReadOnlyCollection<ShopMenuPhoto> Photos => _photos.AsReadOnly();

    private readonly List<MenuOcrJob> _ocrJobs = [];
    public IReadOnlyCollection<MenuOcrJob> OcrJobs => _ocrJobs.AsReadOnly();

    // ReSharper disable once UnusedMember.Local
    private ShopMenu()
    {
    }

    public static ShopMenu Create(Guid coffeeShopId)
    {
        return new ShopMenu
        {
            Id = Guid.NewGuid(),
            CoffeeShopId = coffeeShopId,
            Currency = BusinessConstants.DefaultMenuCurrency,
            ParseStatus = MenuParseStatus.None
        };
    }

    public void MarkParsePending()
    {
        ParseStatus = MenuParseStatus.Pending;
        ParseError = null;
    }

    /// <summary>Every accepted snapshot invalidates older OCR work, including empty and parsed-only snapshots.</summary>
    public void AcceptSnapshot() => InputRevision++;

    public void MarkParseRunning()
    {
        ParseStatus = MenuParseStatus.Running;
        ParseError = null;
    }

    public void MarkParseFailed(string error)
    {
        ParseStatus = MenuParseStatus.Failed;
        ParseError = error.Length > BusinessConstants.MaxMenuParseErrorLength
            ? error[..BusinessConstants.MaxMenuParseErrorLength]
            : error;
    }

    public void ApplyParsedItems(
        IEnumerable<ShopMenuItem> items,
        string? unmatchedJson,
        PriceRange? suggestedPriceRange,
        Guid? updatedByUserId)
    {
        var prepared = items.ToArray();
        var before = Offers();
        if (prepared.Any(i => i.Source == MenuItemSource.Manual))
            InputRevision++;
        var byDrink = prepared.GroupBy(i => i.DrinkDefinitionId).ToDictionary(g => g.Key, g => g.Last());
        // Preserve row IDs so a tracked snapshot update cannot collide with the unique drink index.
        _items.RemoveAll(item => !byDrink.ContainsKey(item.DrinkDefinitionId));
        foreach (var candidate in byDrink.Values)
        {
            var existing = _items.FirstOrDefault(item => item.DrinkDefinitionId == candidate.DrinkDefinitionId);
            if (existing is null) _items.Add(candidate);
            else existing.ApplySnapshot(candidate);
        }
        MarkUpdatedIfOffersChanged(before);
        UnmatchedJson = unmatchedJson;
        SuggestedPriceRange = suggestedPriceRange;
        UpdatedByUserId = updatedByUserId;
        ParseStatus = MenuParseStatus.Ready;
        ParseError = null;
    }

    public void ApplyApprovedManualSnapshot(
        IEnumerable<ShopMenuItem> items,
        Guid updatedByUserId)
    {
        var prepared = items.ToArray();
        if (prepared.Any(item => item.Source != MenuItemSource.Manual))
            throw new DomainException("Approved menu snapshot must contain manual items only.");
        if (prepared.Select(item => item.DrinkDefinitionId).Distinct().Count() != prepared.Length)
            throw new DomainException("Approved menu snapshot contains a repeated coffee drink.");
        var byDrink = prepared.ToDictionary(item => item.DrinkDefinitionId);
        var before = Offers();

        // Preserve the persisted row for a drink already present. Replacing it with another GUID
        // in one SaveChanges can violate the unique (ShopMenuId, DrinkDefinitionId) constraint.
        _items.RemoveAll(item => !byDrink.ContainsKey(item.DrinkDefinitionId));
        foreach (var candidate in prepared)
        {
            var existing = _items.FirstOrDefault(item => item.DrinkDefinitionId == candidate.DrinkDefinitionId);
            if (existing is null)
                _items.Add(candidate);
            else
                existing.ApplyManual(candidate.Availability, candidate.Price);
        }

        MarkUpdatedIfOffersChanged(before);
        UpdatedByUserId = updatedByUserId;
        InputRevision++;
        ParseStatus = MenuParseStatus.Ready;
        ParseError = null;
    }

    /// <summary>
    /// Applies a vision parse on top of the existing menu. A parse only covers the photos it was given, and
    /// manual edits outrank the parser, so items are upserted per drink instead of replacing the whole menu
    /// (which wiped earlier photos' items and every manual price on each re-parse).
    /// </summary>
    public void MergeParsedItems(
        IEnumerable<ShopMenuItem> parsed,
        string? unmatchedJson,
        PriceRange? suggestedPriceRange,
        Guid? updatedByUserId)
    {
        var before = Offers();
        foreach (var item in parsed.GroupBy(i => i.DrinkDefinitionId).Select(g => g.Last()))
        {
            var existing = _items.FirstOrDefault(i => i.DrinkDefinitionId == item.DrinkDefinitionId);
            if (existing is null)
                _items.Add(item);
            else if (existing.Source != MenuItemSource.Manual)
                existing.ApplyParsed(item.Price);
        }
        MarkUpdatedIfOffersChanged(before);

        CompleteParse(unmatchedJson, suggestedPriceRange, updatedByUserId);
    }

    /// <summary>Finishes a parse that produced no catalog matches, so the menu does not stay Pending forever.</summary>
    public void CompleteParse(string? unmatchedJson, PriceRange? suggestedPriceRange, Guid? updatedByUserId)
    {
        UnmatchedJson = unmatchedJson;
        SuggestedPriceRange = suggestedPriceRange ?? SuggestedPriceRange;
        UpdatedByUserId = updatedByUserId;
        ParseStatus = MenuParseStatus.Ready;
        ParseError = null;
    }

    public void ReplacePhotos(IEnumerable<ShopMenuPhoto> photos)
    {
        var replacement = photos.ToArray();
        if (MenuOcrPhotoSet.Hash(_photos) != MenuOcrPhotoSet.Hash(replacement))
        {
            InputRevision++;
            MarkContentUpdated();
        }
        _photos.Clear();
        _photos.AddRange(replacement);
    }

    public void AddPhotos(IEnumerable<ShopMenuPhoto> photos)
    {
        var changed = false;
        foreach (var photo in photos)
        {
            if (_photos.Any(p => p.StorageKey == photo.StorageKey))
                continue;
            _photos.Add(photo);
            changed = true;
        }
        if (changed)
        {
            InputRevision++;
            MarkContentUpdated();
        }
    }

    public Result RemovePhotos(IReadOnlyList<Guid> photoIds)
    {
        if (photoIds is null || photoIds.Count == 0)
            return Result.Ok();

        if (photoIds.Distinct().Count() != photoIds.Count)
            return Result.Fail("Photo list contains duplicate photo IDs.");

        var byId = _photos.ToDictionary(photo => photo.Id);
        foreach (var photoId in photoIds)
        {
            if (!byId.ContainsKey(photoId))
                return Result.Fail($"Photo '{photoId}' does not belong to this menu.");
        }

        foreach (var photoId in photoIds)
            _photos.Remove(byId[photoId]);

        InputRevision++;
        MarkContentUpdated();

        return Result.Ok();
    }

    public void ApplyManualItem(
        Guid drinkDefinitionId,
        MenuItemAvailability availability,
        decimal? price,
        Guid? updatedByUserId)
    {
        var before = Offers();
        var existing = _items.FirstOrDefault(i => i.DrinkDefinitionId == drinkDefinitionId);
        if (existing is null)
            _items.Add(ShopMenuItem.Create(drinkDefinitionId, availability, price, MenuItemSource.Manual));
        else
            existing.ApplyManual(availability, price);

        MarkUpdatedIfOffersChanged(before);
        MarkManualUpdate(updatedByUserId);
    }

    public void ApplyManualItems(IReadOnlyList<ManualShopMenuItemUpdate> updates, Guid? updatedByUserId)
    {
        ManualShopMenuItemUpdateValidator.Validate(updates);

        var before = Offers();
        foreach (var update in updates)
        {
            var existing = _items.FirstOrDefault(item => item.DrinkDefinitionId == update.DrinkDefinitionId);
            if (existing is null)
                _items.Add(ShopMenuItem.Create(update.DrinkDefinitionId, update.Availability,
                    update.Price, MenuItemSource.Manual));
            else
                existing.ApplyManual(update.Availability, update.Price);
        }
        MarkUpdatedIfOffersChanged(before);
        MarkManualUpdate(updatedByUserId);
    }

    public void ApplyOwnerManualItems(
        IReadOnlyList<ManualShopMenuItemUpdate> items, OwnerShopMenuOrder? order, Guid userId)
    {
        if (order is null)
        {
            ApplyManualItems(items, userId);
            return;
        }

        ManualShopMenuItemUpdateValidator.Validate(items);
        var desired = _items.Where(item => item.Availability == MenuItemAvailability.Present)
            .Select(item => item.DrinkDefinitionId).ToHashSet();
        foreach (var item in items)
        {
            if (item.Availability == MenuItemAvailability.Present)
                desired.Add(item.DrinkDefinitionId);
            else
                desired.Remove(item.DrinkDefinitionId);
        }

        desired.IntersectWith(order.EligibleDrinkIds);
        if (order.DrinkIds.Count != desired.Count || order.DrinkIds.Distinct().Count() != desired.Count ||
            !desired.SetEquals(order.DrinkIds))
            throw new DomainException("Menu order must contain every present drink exactly once.");

        if (items.Count > 0)
            ApplyManualItems(items, userId);
        else
        {
            InputRevision++;
            UpdatedByUserId = userId;
        }
        _orderedDrinkIds = order.DrinkIds.ToArray();
    }

    /// <summary>Advances the revision for every accepted manual save, even one that repeats the current offers.</summary>
    public void MarkManualUpdate(Guid? updatedByUserId)
    {
        InputRevision++;
        UpdatedByUserId = updatedByUserId;
        if (ParseStatus == MenuParseStatus.None)
            ParseStatus = MenuParseStatus.Ready;
    }

    public MenuOcrJob QueueOcrJob(IReadOnlyCollection<ShopMenuPhoto> inputPhotos, DateTime nowUtc)
    {
        var job = MenuOcrJob.CreatePublished(this, inputPhotos, nowUtc);
        _ocrJobs.Add(job);
        ActiveOcrJobId = job.Id;
        MarkParsePending();
        return job;
    }

    private (Guid, MenuItemAvailability, decimal?)[] Offers() =>
        _items.OrderBy(item => item.DrinkDefinitionId)
            .Select(item => (item.DrinkDefinitionId, item.Availability, item.Price)).ToArray();

    private void MarkUpdatedIfOffersChanged((Guid, MenuItemAvailability, decimal?)[] before)
    {
        if (!before.SequenceEqual(Offers()))
            MarkContentUpdated();
    }

    private void MarkContentUpdated() => UpdatedAtUtc = DateTime.UtcNow;
}
