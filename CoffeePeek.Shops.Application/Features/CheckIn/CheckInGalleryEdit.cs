using CoffeePeek.Contract.Dtos.CheckIns;
using CoffeePeek.Contract.Events;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Abstractions;
using CoffeePeek.Shops.Domain;
using CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate;
using CoffeePeek.Shops.Domain.Entities;
using Wolverine;
using DomainCheckIn = CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate.CheckIn;

namespace CoffeePeek.Shops.Application.Features.CheckIn;

/// <summary>Gallery replacement shared by the two owner update commands; no storage metadata is trusted from clients.</summary>
public static class CheckInGalleryEdit
{
    public static void Validate(DomainCheckIn checkIn, CheckInPhotoEditDto[]? edits, int? revision)
    {
        if (edits == null) return;
        if (revision != checkIn.ContentRevision)
            throw new ConflictException("The check-in has changed. Reopen it before editing its photos.");
        var gallery = checkIn.ShopPhotos.Where(p => p.Id != checkIn.DrinkPhotoId && p.Id != checkIn.ShelfBagPhotoId).ToArray();
        if (edits.Length > BusinessConstants.MaxCheckInPhotos || edits.Any(p => p == null
            || p.PhotoId.HasValue == (p.StorageKey != null) || p.PhotoId == Guid.Empty
            || p.StorageKey != null && (string.IsNullOrWhiteSpace(p.StorageKey) || p.StorageKey.Length > 255)
            || p.PhotoId.HasValue && gallery.All(old => old.Id != p.PhotoId)))
            throw new ValidationException("Photos must keep this gallery's IDs or reference new uploads; at most five are allowed.");
        if (edits.Where(p => p.PhotoId.HasValue).Select(p => p.PhotoId).Distinct().Count() != edits.Count(p => p.PhotoId.HasValue)
            || edits.Where(p => p.StorageKey != null).Select(p => p.StorageKey).Distinct(StringComparer.Ordinal).Count() != edits.Count(p => p.StorageKey != null))
            throw new ValidationException("Gallery photos must be distinct.");
    }

    /// <summary>Call after Validate and scalar validation, inside the existing row-version/outbox transaction.</summary>
    public static async Task ApplyAsync(DomainCheckIn checkIn, CheckInPhotoEditDto[]? edits,
        IQueryCheckInRepository repository, IUploadedPhotoLookup lookup, IMessageBus bus, CancellationToken ct)
    {
        if (edits == null) return;
        var keys = edits.Where(p => p.StorageKey != null).Select(p => p.StorageKey!).ToArray();
        var uploads = await ClaimAsync(checkIn, keys, repository, lookup, ct);
        var existing = checkIn.ShopPhotos.ToDictionary(p => p.Id);
        var ordered = edits.Select((edit, index) => edit.PhotoId is { } id ? existing[id] : Photo(uploads[edit.StorageKey!], checkIn.UserId, index)).ToArray();
        var removed = checkIn.ReplaceGalleryPhotos(ordered);
        foreach (var photo in removed)
            await bus.PublishAsync(new CheckInPhotoDetachedEvent(checkIn.UserId, checkIn.Id, photo.Id, DateTime.UtcNow));
        if (uploads.Count > 0)
            await bus.PublishAsync(new CheckInPhotosAttachedEvent(checkIn.UserId, checkIn.Id,
                uploads.Values.Select(p => p.StorageKey).ToArray(), DateTime.UtcNow));
    }

    private static async Task<Dictionary<string, ClaimedCheckInPhotoDto>> ClaimAsync(DomainCheckIn checkIn, string[] keys,
        IQueryCheckInRepository repository, IUploadedPhotoLookup lookup, CancellationToken ct)
    {
        if (keys.Length == 0) return new(StringComparer.Ordinal);
        if (await repository.ArePhotoKeysUsedAsync(keys, ct))
            throw new ValidationException("One or more photos are already attached to content.");
        // A previously detached key can still exist in Media until its outbox event arrives.
        // Only fresh, unbound Pending uploads may be added; retained photos use their IDs.
        var unused = await lookup.ResolveAsync(checkIn.UserId, keys, ct);
        if (!unused.Succeeded || unused.Photos.Count != keys.Length
            || unused.Photos.Select(p => p.StorageKey).Distinct(StringComparer.Ordinal).Count() != keys.Length
            || keys.Any(key => unused.Photos.All(p => p.StorageKey != key)))
            throw new ValidationException("One or more photos are unavailable or have already been attached.");
        var claim = await lookup.ClaimForCheckInAsync(checkIn.UserId, checkIn.Id, keys, ct);
        if (!claim.Succeeded || claim.Photos.Count != keys.Length
            || claim.Photos.Select(p => p.RequestedStorageKey).Distinct(StringComparer.Ordinal).Count() != keys.Length
            || keys.Any(key => claim.Photos.All(p => p.RequestedStorageKey != key)))
            throw new ValidationException("Photos could not be claimed for this check-in.");
        return claim.Photos.ToDictionary(p => p.RequestedStorageKey, StringComparer.Ordinal);
    }

    private static CheckInPhoto Photo(ClaimedCheckInPhotoDto photo, Guid owner, int index) =>
        new(photo.FileName, photo.ContentType, photo.StorageKey, photo.SizeBytes, owner, index, photo.PhotoId);
}
