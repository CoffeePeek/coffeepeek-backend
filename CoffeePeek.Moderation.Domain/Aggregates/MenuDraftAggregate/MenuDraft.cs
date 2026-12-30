using CoffeePeek.Moderation.Domain.Aggregates.Enums;
using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Moderation.Domain.Aggregates.MenuDraftAggregate;

public sealed class MenuDraft
{
    public const int MaxPhotos = 4;
    public const string DefaultCurrency = "BYN";
    public const int MaxParseErrorLength = 1000;

    /// <summary>Last change to drinks, prices or photos; identical saves, parse requests and failures do not move it.</summary>
    public DateTime? UpdatedAtUtc { get; private set; }
    public string Currency { get; private set; } = DefaultCurrency;
    public int ParseStatus { get; private set; }
    public string? ParseError { get; private set; }
    public Guid? ParseRequestId { get; private set; }
    public int? SuggestedPriceRange { get; private set; }
    private readonly List<MenuDraftItem> _items = [];
    private readonly List<MenuDraftPhoto> _photos = [];
    private readonly List<MenuDraftUnmatched> _unmatched = [];
    public IReadOnlyList<MenuDraftItem> Items => _items.AsReadOnly();
    public IReadOnlyList<MenuDraftPhoto> Photos => _photos.AsReadOnly();
    public IReadOnlyList<MenuDraftUnmatched> Unmatched => _unmatched.AsReadOnly();

    public static MenuDraft CreateEmpty() =>
        new()
        {
            Currency = DefaultCurrency,
            ParseStatus = (int)MenuDraftParseStatus.None
        };

    /// <returns>False when every photo is already attached: nothing changes, and a running or finished parse stays valid.</returns>
    public bool AttachPhotos(
        IReadOnlyList<(string FileName, string ContentType, string StorageKey, long SizeBytes)> photos,
        DateTime utcNow)
    {
        if (photos.Count == 0 || photos.Any(p => string.IsNullOrWhiteSpace(p.FileName)
                || string.IsNullOrWhiteSpace(p.ContentType) || string.IsNullOrWhiteSpace(p.StorageKey) || p.SizeBytes <= 0))
            throw new DomainException("Menu photos require valid upload metadata.");
        if (Photos.Select(p => p.StorageKey).Concat(photos.Select(p => p.StorageKey)).Distinct().Count() > MaxPhotos)
            throw new DomainException($"A menu can contain at most {MaxPhotos} photos.");
        var photoCount = _photos.Count;
        foreach (var photo in photos)
        {
            if (Photos.Any(p => p.StorageKey == photo.StorageKey))
                continue;

            _photos.Add(new MenuDraftPhoto
            {
                Id = Guid.NewGuid(),
                FileName = photo.FileName,
                ContentType = photo.ContentType,
                StorageKey = photo.StorageKey,
                SizeBytes = photo.SizeBytes
            });
        }

        if (_photos.Count == photoCount)
            return false;
        UpdatedAtUtc = utcNow;
        MarkParsePending();
        return true;
    }

    public void MarkParsePending()
    {
        if (Photos.Count == 0)
            throw new DomainException("Attach menu photos before parsing.");
        ParseStatus = (int)MenuDraftParseStatus.Pending;
        ParseRequestId = Guid.NewGuid();
        ParseError = null;
    }

    public bool ApplyParseResult(
        bool success,
        string? error,
        int? suggestedPriceRange,
        IReadOnlyList<MenuDraftItem> items,
        IReadOnlyList<MenuDraftUnmatched> unmatched,
        DateTime utcNow,
        Guid? requestId = null)
    {
        // A manual edit, retry, or newer request invalidates results from an older parse.
        if (ParseRequestId != requestId || ParseStatus != (int)MenuDraftParseStatus.Pending)
            return false;
        if (success)
        {
            items = items.Where(item => item is not null && item.Price is > 0).ToArray();
            ValidateItems(items);
            if (suggestedPriceRange.HasValue && !Enum.IsDefined((PriceRange)suggestedPriceRange.Value))
                throw new DomainException("Unknown suggested price range.");
        }
        if (!success)
        {
            ParseStatus = (int)MenuDraftParseStatus.Failed;
            ParseError = ClipError(error);
            return true;
        }

        var before = Offers();
        _items.RemoveAll(i => i.Source != (int)MenuDraftItemSource.Manual);
        _items.AddRange(items.Where(parsed => !_items.Any(manual =>
            string.Equals(manual.Slug.Trim(), parsed.Slug.Trim(), StringComparison.OrdinalIgnoreCase))));
        MarkUpdatedIfOffersChanged(before, utcNow);
        _unmatched.Clear();
        _unmatched.AddRange(unmatched);
        SuggestedPriceRange = suggestedPriceRange;
        ParseStatus = (int)MenuDraftParseStatus.Ready;
        ParseError = null;
        return true;
    }

    public void ApplyManualItems(IReadOnlyList<MenuDraftItem> edits, DateTime utcNow)
    {
        ValidateItems(edits);
        var before = Offers();
        foreach (var edit in edits)
        {
            var existing = Items.FirstOrDefault(i =>
                string.Equals(i.Slug.Trim(), edit.Slug.Trim(), StringComparison.OrdinalIgnoreCase));
            var replacement = new MenuDraftItem
            {
                Slug = edit.Slug.Trim(),
                Availability = edit.Availability,
                Price = edit.Availability == (int)MenuDraftAvailability.Present ? edit.Price : null,
                Source = (int)MenuDraftItemSource.Manual,
                NameRu = string.IsNullOrWhiteSpace(edit.NameRu) ? existing?.NameRu ?? "" : edit.NameRu,
                NameEn = string.IsNullOrWhiteSpace(edit.NameEn) ? existing?.NameEn ?? "" : edit.NameEn,
                Category = edit.Category == 0 ? existing?.Category ?? 0 : edit.Category
            };
            if (existing is null)
                _items.Add(replacement);
            else
                _items[_items.IndexOf(existing)] = replacement;
        }

        MarkUpdatedIfOffersChanged(before, utcNow);
        ParseRequestId = null;
        ParseStatus = (int)MenuDraftParseStatus.Ready;
        ParseError = null;
    }

    private (string, int, decimal?)[] Offers() =>
        _items.Select(item => (Slug: item.Slug.Trim().ToLowerInvariant(), item.Availability, item.Price))
            .OrderBy(offer => offer.Slug, StringComparer.Ordinal).ToArray();

    private void MarkUpdatedIfOffersChanged((string, int, decimal?)[] before, DateTime utcNow)
    {
        if (!before.SequenceEqual(Offers()))
            UpdatedAtUtc = utcNow;
    }

    private static void ValidateItems(IReadOnlyList<MenuDraftItem> items)
    {
        if (items is null)
            throw new DomainException("Menu items are required.");
        foreach (var item in items)
        {
            if (item is null || string.IsNullOrWhiteSpace(item.Slug))
                throw new DomainException("Menu item slug is required.");
            CoffeePeek.Shared.Kernel.Menu.MenuItemValues.Validate(item.Availability, item.Price);
        }
        if (items.Select(i => i.Slug.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != items.Count)
            throw new DomainException("Menu item slugs must be unique.");
    }

    public void ValidateForPublication() =>
        ValidateItems(Items.Where(item => item.Source == (int)MenuDraftItemSource.Manual).ToArray());

    private static string? ClipError(string? error)
    {
        if (string.IsNullOrWhiteSpace(error))
            return error;
        return error.Length <= MaxParseErrorLength ? error : error[..MaxParseErrorLength];
    }
}
