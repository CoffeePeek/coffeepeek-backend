using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CoffeePeek.Contract.Dtos;
using CoffeePeek.Contract.Dtos.CheckIns;
using CoffeePeek.Contract.Events;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Abstractions;
using CoffeePeek.Shops.Application.Features.CheckIn;
using CoffeePeek.Shops.Application.PublicAddresses;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Drinks;
using CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate;
using CoffeePeek.Shops.Domain.Entities;
using Moq;
using Wolverine;
using DomainCheckIn = CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate.CheckIn;

namespace CoffeePeek.Shops.Application.Tests.Features.CheckIn;

public class CheckInGalleryEditTests
{
    private readonly Mock<IQueryCheckInRepository> repository = new();
    private readonly Mock<IUploadedPhotoLookup> uploads = new();
    private readonly Mock<IMessageBus> bus = new();

    private static DomainCheckIn Entry()
    {
        var entry = DomainCheckIn.CreateUnified(Guid.NewGuid(), Guid.NewGuid(), "author", "note",
            null, DateTime.UtcNow, CheckInVisibility.Private);
        entry.AddPhotos([new("one.jpg", "image/jpeg", "first", 10, entry.UserId),
            new("two.jpg", "image/jpeg", "second", 10, entry.UserId, 1)]);
        return entry;
    }

    [Fact]
    public async Task OmittedEditsPreserveAlbumWithoutClaimOrEvents()
    {
        var entry = Entry();
        var original = entry.ShopPhotos.ToArray();
        var revision = entry.ContentRevision;
        CheckInGalleryEdit.Validate(entry, null, null);
        await CheckInGalleryEdit.ApplyAsync(entry, null, repository.Object, uploads.Object, bus.Object, default);
        Assert.Equal(original, entry.ShopPhotos);
        Assert.Equal(revision, entry.ContentRevision);
        uploads.VerifyNoOtherCalls();
        bus.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ReorderRetainsTheSameMediaRowsAndRequiresNoUpload()
    {
        var entry = Entry();
        var original = entry.ShopPhotos.ToArray();
        var edits = original.Reverse().Select(p => new CheckInPhotoEditDto(p.Id)).ToArray();
        CheckInGalleryEdit.Validate(entry, edits, entry.ContentRevision);
        await CheckInGalleryEdit.ApplyAsync(entry, edits, repository.Object, uploads.Object, bus.Object, default);
        Assert.Same(original[1], entry.ShopPhotos.OrderBy(p => p.SortIndex).First());
        Assert.Equal(new[] { 0, 1 }, entry.ShopPhotos.OrderBy(p => p.SortIndex).Select(p => p.SortIndex));
        uploads.VerifyNoOtherCalls();
        bus.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ExplicitEmptyClearsGalleryAndEmitsDetachForEveryRemovedPhoto()
    {
        var entry = Entry();
        var ids = entry.ShopPhotos.Select(p => p.Id).ToArray();
        CheckInGalleryEdit.Validate(entry, [], entry.ContentRevision);
        await CheckInGalleryEdit.ApplyAsync(entry, [], repository.Object, uploads.Object, bus.Object, default);
        Assert.Empty(entry.ShopPhotos);
        foreach (var id in ids)
            bus.Verify(b => b.PublishAsync(It.Is<CheckInPhotoDetachedEvent>(e => e.PhotoId == id)), Times.Once);
        uploads.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task AdditionUsesTrustedMetadataAndClaimedIdAlongsideKeptPhotos()
    {
        var entry = Entry();
        var kept = entry.ShopPhotos.First();
        var photoId = Guid.NewGuid();
        uploads.Setup(p => p.ResolveAsync(entry.UserId, It.IsAny<IReadOnlyCollection<string>>(), default))
            .ReturnsAsync(new UploadedPhotoLookupResult(true, [new("new", "trusted.jpg", "image/jpeg", 99)]));
        uploads.Setup(p => p.ClaimForCheckInAsync(entry.UserId, entry.Id, It.IsAny<IReadOnlyCollection<string>>(), default, null))
            .ReturnsAsync(new CheckInPhotoClaimResult(true, [new(photoId, "new", "private/new", "trusted.jpg", "image/jpeg", 99)]));
        var edits = new[] { new CheckInPhotoEditDto(StorageKey: "new"), new CheckInPhotoEditDto(kept.Id) };
        CheckInGalleryEdit.Validate(entry, edits, entry.ContentRevision);
        await CheckInGalleryEdit.ApplyAsync(entry, edits, repository.Object, uploads.Object, bus.Object, default);
        var ordered = entry.ShopPhotos.OrderBy(p => p.SortIndex).ToArray();
        Assert.Equal(photoId, ordered[0].Id);
        Assert.Equal("trusted.jpg", ordered[0].FileName);
        Assert.Equal("private/new", ordered[0].StorageKey);
        Assert.Same(kept, ordered[1]);
        bus.Verify(b => b.PublishAsync(It.Is<CheckInPhotosAttachedEvent>(e => e.StorageKeys.Single() == "private/new")), Times.Once);
    }

    [Fact]
    public void StaleRevisionUnknownIdsDuplicatesAndInvalidReferencesFailBeforeMutation()
    {
        var entry = Entry();
        var id = entry.ShopPhotos.First().Id;
        Assert.Throws<ConflictException>(() => CheckInGalleryEdit.Validate(entry, [], entry.ContentRevision - 1));
        foreach (var edits in new CheckInPhotoEditDto[][] {
            [new(Guid.NewGuid())], [new(id), new(id)], [new(StorageKey: "new"), new(StorageKey: "new")],
            [new(id, "new")], [new()], [new(Guid.Empty)], [new(StorageKey: " ")],
            Enumerable.Range(0, 6).Select(i => new CheckInPhotoEditDto(StorageKey: i.ToString())).ToArray() })
            Assert.Throws<ValidationException>(() => CheckInGalleryEdit.Validate(entry, edits, entry.ContentRevision));
        Assert.Equal(2, entry.ShopPhotos.Count);
    }

    [Fact]
    public async Task FailedClaimLeavesOriginalPhotosAndRevisionUntouched()
    {
        var entry = Entry();
        var revision = entry.ContentRevision;
        uploads.Setup(p => p.ResolveAsync(entry.UserId, It.IsAny<IReadOnlyCollection<string>>(), default))
            .ReturnsAsync(new UploadedPhotoLookupResult(true, [new("new", "trusted.jpg", "image/jpeg", 99)]));
        uploads.Setup(p => p.ClaimForCheckInAsync(entry.UserId, entry.Id, It.IsAny<IReadOnlyCollection<string>>(), default, null))
            .ReturnsAsync(new CheckInPhotoClaimResult(false, []));
        await Assert.ThrowsAsync<ValidationException>(() => CheckInGalleryEdit.ApplyAsync(entry,
            [new(StorageKey: "new")], repository.Object, uploads.Object, bus.Object, default));
        Assert.Equal(2, entry.ShopPhotos.Count);
        Assert.Equal(revision, entry.ContentRevision);
        bus.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task PreviouslyAttachedUploadCannotBeReattachedBeforeItsDetachEventArrives()
    {
        var entry = Entry();
        var original = entry.ShopPhotos.ToArray();
        var revision = entry.ContentRevision;
        uploads.Setup(p => p.ResolveAsync(entry.UserId, It.IsAny<IReadOnlyCollection<string>>(), default))
            .ReturnsAsync(new UploadedPhotoLookupResult(true, []));
        await Assert.ThrowsAsync<ValidationException>(() => CheckInGalleryEdit.ApplyAsync(entry,
            [new(StorageKey: "detached-but-not-yet-deleted")], repository.Object, uploads.Object, bus.Object, default));
        Assert.Equal(original, entry.ShopPhotos);
        Assert.Equal(revision, entry.ContentRevision);
        uploads.Verify(p => p.ClaimForCheckInAsync(It.IsAny<Guid>(), It.IsAny<Guid>(),
            It.IsAny<IReadOnlyCollection<string>>(), default, null), Times.Never);
        bus.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task HomeUpdateClearsOnlyGalleryAndAcknowledgesTheEditWhileKeepingTheBagCard()
    {
        var now = DateTime.UtcNow;
        var entry = DomainCheckIn.CreateHome(Guid.NewGuid(), "author", "note", now, DateOnly.FromDateTime(now), null,
            null, "Ethiopia", null, null, null);
        var bag = Guid.NewGuid();
        entry.SetBeanSource(bag, "roaster");
        var card = new CheckInPhoto("bag.png", "image/png", "bag-card", 10, entry.UserId);
        entry.AttachShelfBagPhoto(card);
        entry.AddPhotos([new("one.jpg", "image/jpeg", "first", 10, entry.UserId)]);
        repository.Setup(r => r.GetTrackedByIdAsync(entry.Id, default)).ReturnsAsync(entry);
        var request = new UpdateHomeCheckInRequest { PreparedAt = now.ToString("O"), PreparedOn = DateOnly.FromDateTime(now),
            ShelfBagId = bag, ShowShelfBag = true, PhotoEdits = [], PhotoRevision = entry.ContentRevision };
        var result = await UpdateHomeCheckInHandler.Handle(new UpdateHomeCheckInCommand(entry.Id, entry.UserId, request),
            repository.Object, Mock.Of<IDrinkCatalog>(), Mock.Of<IPublicAddressService>(), uploads.Object,
            Mock.Of<IUnitOfWork>(), bus.Object, default);
        Assert.True(result.IsSuccess);
        Assert.True(result.Data.PhotoEditsApplied);
        Assert.Empty(result.Data.Photos);
        Assert.Equal(card.Id, result.Data.ShelfBagPhoto!.Id);
        Assert.Same(card, entry.ShopPhotos.Single());
        uploads.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task AnotherAccountCannotReplaceAnOwnedAlbumOrClaimAnyNewUpload()
    {
        var entry = Entry();
        repository.Setup(r => r.GetTrackedByIdAsync(entry.Id, default)).ReturnsAsync(entry);
        var command = new UpdateUnifiedCheckInCommand(entry.Id, Guid.NewGuid(), new(PhotoEdits: [], PhotoRevision: entry.ContentRevision));
        await Assert.ThrowsAsync<NotFoundException>(() => UpdateUnifiedCheckInHandler.Handle(command,
            repository.Object, Mock.Of<IDrinkCatalog>(), uploads.Object, Mock.Of<IUnitOfWork>(), bus.Object, default));
        Assert.Equal(2, entry.ShopPhotos.Count);
        uploads.VerifyNoOtherCalls();
        bus.VerifyNoOtherCalls();
    }
}
