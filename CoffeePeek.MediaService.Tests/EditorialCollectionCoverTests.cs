using System.Text.Json;
using CoffeePeek.Contract.Dtos.EditorialCollections;
using CoffeePeek.Contract.Events;
using CoffeePeek.MediaService.Configuration;
using CoffeePeek.MediaService.Consumers;
using CoffeePeek.MediaService.Controllers;
using CoffeePeek.MediaService.Data;
using CoffeePeek.MediaService.Events;
using CoffeePeek.MediaService.Handlers;
using CoffeePeek.MediaService.Repositories;
using CoffeePeek.MediaService.Services;
using CoffeePeek.MediaService.Services.Variants;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shared.Kernel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SkiaSharp;

namespace CoffeePeek.MediaService.Tests;

public sealed class EditorialCollectionCoverTests
{
    private readonly Guid _actor = Guid.NewGuid();
    private readonly Guid _collection = Guid.NewGuid();
    private readonly Mock<IPhotoRepository> _photos = new();
    private readonly Mock<IStorageService> _storage = new();
    private readonly Mock<IUnitOfWork> _unit = new();
    private readonly Dictionary<string, byte[]> _objects = [];
    private CancellationToken Ct => TestContext.Current.CancellationToken;
    private EditorialCoverObjects Objects => new(_storage.Object);

    public EditorialCollectionCoverTests()
    {
        _storage.Setup(s => s.GetObjectSize(It.IsAny<string>(), BucketType.CheckIn, It.IsAny<CancellationToken>()))
            .ReturnsAsync((string key, BucketType _, CancellationToken _) => _objects.TryGetValue(key, out var bytes) ? bytes.LongLength : (long?)null);
        _storage.Setup(s => s.CopyToAsync(It.IsAny<string>(), BucketType.CheckIn, It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .Returns((string key, BucketType _, Stream stream, CancellationToken ct) => stream.WriteAsync(_objects[key], ct).AsTask());
        _storage.Setup(s => s.Put(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<long>(), BucketType.CheckIn, It.IsAny<CancellationToken>()))
            .Returns(async (string key, string _, Stream stream, long _, BucketType _, CancellationToken ct) =>
            {
                using var buffer = new MemoryStream();
                await stream.CopyToAsync(buffer, ct);
                _objects[key] = buffer.ToArray();
            });
        _storage.Setup(s => s.Delete(It.IsAny<string>(), BucketType.CheckIn, It.IsAny<CancellationToken>()))
            .Callback((string key, BucketType _, CancellationToken _) => _objects.Remove(key)).Returns(Task.CompletedTask);
        _photos.Setup(r => r.AcquireClaimLocksAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mock.Of<IAsyncDisposable>());
    }

    private PhotoMetadata Upload()
    {
        var photo = PhotoMetadata.Pending("source.png", "image/png", $"editorial-covers/uploads/{Guid.NewGuid():N}.png", 100,
            BucketType.CheckIn, OwnerType.EditorialCollection, _collection);
        photo.CollectionId = _collection;
        photo.EditorialUploadedById = _actor;
        _objects[photo.StorageKey] = Image(900, 1200);
        _photos.Setup(r => r.GetClaimPhotosAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([photo]);
        _photos.Setup(r => r.GetByIdAsync(photo.Id, It.IsAny<CancellationToken>())).ReturnsAsync(photo);
        return photo;
    }

    private Task<CoffeePeek.Shared.Kernel.Response.Response<ClaimedEditorialCollectionCoverDto>> Claim(PhotoMetadata photo,
        Guid? actor = null, Guid? collection = null) => new ClaimEditorialCollectionCoverHandler(_photos.Object, Objects, _unit.Object)
        .ClaimAsync(new(collection ?? _collection, photo.OriginalStorageKey ?? photo.StorageKey), actor ?? _actor, Ct);

    private static byte[] Image(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.SaddleBrown);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }

    [Fact]
    public async Task ValidUploadRetainsPrivateSourceAndProducesTwoThreeByTwoVariantsUntilCommitted()
    {
        var photo = Upload();
        var raw = photo.StorageKey;
        var source = _objects[raw];

        var result = await Claim(photo);

        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal(_collection, photo.OwnerId);
        Assert.NotEqual(_actor, photo.OwnerId);
        Assert.Equal(OwnerType.EditorialCollection, photo.OwnerType);
        Assert.Equal(PhotoStatus.Pending, photo.Status);
        Assert.Equal(source, _objects[EditorialCoverStorageKey.Source(photo.Id)]);
        Assert.Equal("image/png", photo.EditorialSourceContentType);
        Assert.Equal("image/jpeg", result.Data.ContentType);
        foreach (var key in new[] { EditorialCoverStorageKey.Card(photo.Id), EditorialCoverStorageKey.Thumbnail(photo.Id) })
        {
            using var bitmap = SKBitmap.Decode(_objects[key]);
            Assert.Equal(1.5, (double)bitmap.Width / bitmap.Height, 3);
        }
        Assert.False(_objects.ContainsKey(raw));
        _storage.Verify(s => s.MarkAsPermanent(It.IsAny<string>(), BucketType.CheckIn, Ct), Times.Never);
        Assert.True((await Claim(photo)).IsSuccess);
        _storage.Verify(s => s.Put(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<long>(), BucketType.CheckIn, Ct), Times.Exactly(3));

        await new EditorialCollectionCoverAttachedHandler(_photos.Object, Objects, _unit.Object)
            .Handle(new(_collection, photo.Id), Ct);
        Assert.Equal(PhotoStatus.Confirmed, photo.Status);
        _storage.Verify(s => s.MarkAsPermanent(It.IsAny<string>(), BucketType.CheckIn, Ct), Times.Exactly(3));
    }

    [Theory]
    [InlineData("wrong-actor")]
    [InlineData("wrong-collection")]
    [InlineData("personal")]
    [InlineData("check-in")]
    [InlineData("expired")]
    public async Task ClaimRejectsUploadsOutsideTheEditorialReservation(string reason)
    {
        var photo = Upload();
        if (reason == "personal") photo.OwnerType = OwnerType.Shop;
        if (reason == "check-in") photo.CheckInId = Guid.NewGuid();
        if (reason == "expired") photo.UploadedAt = DateTime.UtcNow.AddDays(-2);
        var result = await Claim(photo, reason == "wrong-actor" ? Guid.NewGuid() : null,
            reason == "wrong-collection" ? Guid.NewGuid() : null);
        Assert.False(result.IsSuccess);
        _storage.Verify(s => s.Put(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<BucketType>(), Ct), Times.Never);
    }

    [Fact]
    public async Task MissingUploadReturnsAValidationFailure()
    {
        var photo = Upload();
        _photos.Setup(r => r.GetClaimPhotosAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        Assert.False((await Claim(photo)).IsSuccess);
        _storage.Verify(s => s.Put(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<BucketType>(), Ct), Times.Never);
    }

    [Theory]
    [InlineData("corrupt")]
    [InlineData("oversized-dimensions")]
    [InlineData("wrong-crop-ratio")]
    public async Task InvalidImageOrCropCannotBeSavedAsACover(string reason)
    {
        var photo = Upload();
        if (reason == "corrupt") _objects[photo.StorageKey] = "not an image"u8.ToArray();
        if (reason == "oversized-dimensions") _objects[photo.StorageKey] = Image(1281, 1200);
        if (reason == "wrong-crop-ratio") photo.EditorialCropJson = JsonSerializer.Serialize(new EditorialCoverCrop(0, 0, 1, 1));
        Assert.False((await Claim(photo)).IsSuccess);
        Assert.Equal(PhotoStatus.Deleted, photo.Status);
        Assert.Empty(_objects);
    }

    [Fact]
    public async Task ExplicitCropControlsTheResultAndTheSealedSourceSurvivesARetryAfterSaveFailure()
    {
        var photo = Upload();
        photo.EditorialCropJson = JsonSerializer.Serialize(new EditorialCoverCrop(0, 0.25, 1, 0.5));
        var source = _objects[photo.StorageKey];
        _unit.SetupSequence(u => u.SaveChangesAsync(Ct)).ReturnsAsync(1).ThrowsAsync(new IOException("DB commit failed"));
        await Assert.ThrowsAsync<IOException>(() => Claim(photo));
        var canonical = _objects[EditorialCoverStorageKey.Source(photo.Id)];
        Assert.Equal(source, canonical);
        _objects[photo.OriginalStorageKey!] = Image(100, 100);
        photo.StorageKey = photo.OriginalStorageKey!;
        photo.CollectionCoverValidatedAtUtc = null;
        _unit.Setup(u => u.SaveChangesAsync(Ct)).ReturnsAsync(1);
        Assert.True((await Claim(photo)).IsSuccess);
        Assert.Equal(canonical, _objects[EditorialCoverStorageKey.Source(photo.Id)]);
    }

    [Fact]
    public async Task PersonalDeletionDoesNotRemoveServiceOwnedAssets()
    {
        var photo = Upload();
        await new DeletePhotoHandler(_photos.Object, _unit.Object, _storage.Object, Mock.Of<IPhotoVariantQueue>())
            .Handle(new DeletePhotoFromStorageEvent(photo.Id, photo.StorageKey), Ct);
        await new PhotoReplacedHandler(_photos.Object)
            .Handle(new PhotoReplacedEvent(photo.Id, photo.StorageKey, Guid.NewGuid(), "Shop", _actor, DateTime.UtcNow), Ct);
        await new CollectionCoverReleasedHandler(_photos.Object, _storage.Object, _unit.Object)
            .Handle(new CollectionCoverReleasedEvent(_collection, _collection, photo.Id, DateTime.UtcNow), Ct);
        Assert.Equal(PhotoStatus.Pending, photo.Status);
        _storage.Verify(s => s.Delete(It.IsAny<string>(), It.IsAny<BucketType>(), Ct), Times.Never);
    }

    [Fact]
    public async Task LateOrWrongAttachmentCannotConfirmAnotherCollectionOrPersonalPhoto()
    {
        var photo = Upload();
        Assert.True((await Claim(photo)).IsSuccess);
        var handler = new EditorialCollectionCoverAttachedHandler(_photos.Object, Objects, _unit.Object);
        await handler.Handle(new(Guid.NewGuid(), photo.Id), Ct);
        photo.OwnerType = OwnerType.Shop;
        await handler.Handle(new(_collection, photo.Id), Ct);
        Assert.Equal(PhotoStatus.Pending, photo.Status);
        _storage.Verify(s => s.MarkAsPermanent(It.IsAny<string>(), It.IsAny<BucketType>(), Ct), Times.Never);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public async Task CleanupRetainsReferencedRevisionsAndDefersWhenShopsIsUnavailable(bool? referenced)
    {
        var photo = Upload();
        Assert.True((await Claim(photo)).IsSuccess);
        photo.ClaimedAtUtc = photo.UploadedAt = DateTime.UtcNow.AddDays(-2);
        await using var db = new MediaDbContext(new DbContextOptionsBuilder<MediaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Photos.Add(photo);
        await db.SaveChangesAsync(Ct);
        var lookup = new Mock<IEditorialCoverReferenceLookup>();
        lookup.Setup(l => l.IsReferencedAsync(_collection, photo.Id, Ct)).ReturnsAsync(referenced);
        var cleanup = new EditorialCoverCleanup(db, _photos.Object, Objects, lookup.Object, TimeProvider.System, _unit.Object, NullLogger<EditorialCoverCleanup>.Instance);
        _unit.Invocations.Clear();

        await cleanup.RunAsync(Ct);

        if (referenced == true)
        {
            Assert.Equal(PhotoStatus.Confirmed, photo.Status);
            Assert.True(_objects.ContainsKey(EditorialCoverStorageKey.Source(photo.Id)));
            _storage.Verify(s => s.MarkAsPermanent(It.IsAny<string>(), BucketType.CheckIn, Ct), Times.Exactly(3));
        }
        else if (referenced == false)
        {
            Assert.Empty(_objects);
            Assert.Equal(EntityState.Deleted, db.Entry(photo).State);
        }
        else
        {
            Assert.Equal(PhotoStatus.Pending, photo.Status);
            Assert.Equal(3, _objects.Count);
            _unit.Verify(u => u.SaveChangesAsync(Ct), Times.Never);
        }
    }

    [Fact]
    public async Task InternalDownloadRejectsUntrustedCallerBeforeReadingAnyStorage()
    {
        await using var db = new MediaDbContext(new DbContextOptionsBuilder<MediaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var reader = new Mock<ICheckInPhotoReader>();
        var controller = new InternalEditorialCollectionCoversController(new(_photos.Object, Objects, _unit.Object), db,
            reader.Object, Mock.Of<IUserContext>(), Options.Create(new GatewayAuthOptions { SecretKey = new string('s', 32) }))
        { ControllerContext = new() { HttpContext = new DefaultHttpContext() } };
        Assert.IsType<UnauthorizedResult>(await controller.Download(_collection, Guid.NewGuid(), Ct));
        reader.Verify(r => r.CopyToAsync(It.IsAny<string>(), It.IsAny<Stream>(), Ct), Times.Never);
    }

    [Theory]
    [InlineData("source", "image/png")]
    [InlineData("card", "image/jpeg")]
    [InlineData("thumbnail", "image/jpeg")]
    public async Task TrustedReadsSelectOnlyValidatedEditorialVariants(string variant, string type)
    {
        var photo = Upload();
        Assert.True((await Claim(photo)).IsSuccess);
        await using var db = new MediaDbContext(new DbContextOptionsBuilder<MediaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Photos.Add(photo);
        await db.SaveChangesAsync(Ct);
        var reader = new Mock<ICheckInPhotoReader>();
        var secret = new string('s', 32);
        var controller = new InternalEditorialCollectionCoversController(new(_photos.Object, Objects, _unit.Object), db,
            reader.Object, Mock.Of<IUserContext>(), Options.Create(new GatewayAuthOptions { SecretKey = secret }))
        { ControllerContext = new() { HttpContext = new DefaultHttpContext() } };
        controller.Request.Headers[GatewayHeaderConsts.XGatewayAuth] = secret;

        Assert.IsType<EmptyResult>(await controller.Download(_collection, photo.Id, Ct, variant));
        Assert.Equal(type, controller.Response.ContentType);
        Assert.Equal("private, no-store", controller.Response.Headers.CacheControl);
        reader.Verify(r => r.CopyToAsync(EditorialCoverStorageKey.Variant(photo.Id, variant)!, It.IsAny<Stream>(), Ct), Times.Once);
        Assert.IsType<NotFoundResult>(await controller.Download(Guid.NewGuid(), photo.Id, Ct, variant));
        Assert.IsType<NotFoundResult>(await controller.Download(_collection, photo.Id, Ct, "invalid"));
        photo.OwnerType = OwnerType.Shop;
        await db.SaveChangesAsync(Ct);
        Assert.IsType<NotFoundResult>(await controller.Download(_collection, photo.Id, Ct, variant));
        reader.Verify(r => r.CopyToAsync(It.IsAny<string>(), It.IsAny<Stream>(), Ct), Times.Once);
    }

    [Fact]
    public void UploadReservationRequiresAStaffRoleAndDoesNotIntroduceAnAccountForeignKey()
    {
        var authorization = Assert.Single(typeof(EditorialCollectionCoverUploadsController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>());
        Assert.Equal("Admin,Moderator", authorization.Roles);
        using var db = new MediaDbContext(new DbContextOptionsBuilder<MediaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        Assert.Empty(db.Model.FindEntityType(typeof(PhotoMetadata))!.GetForeignKeys());
    }

    [Fact]
    public async Task RepeatedReservationUsesTheSameServiceOwnedPhotoAndRejectsChangedPayload()
    {
        var user = new Mock<IUserContext>();
        user.Setup(u => u.GetUserIdOrThrow()).Returns(_actor);
        PhotoMetadata? saved = null;
        _photos.Setup(p => p.Add(It.IsAny<PhotoMetadata>())).Callback((PhotoMetadata photo) => saved = photo);
        _photos.Setup(p => p.GetByIdAsync(It.IsAny<Guid>(), Ct))
            .ReturnsAsync((Guid id, CancellationToken _) => saved?.Id == id ? saved : null);
        _storage.Setup(s => s.GetEditorialCoverUploadUrlAsync(It.IsAny<Guid>(), "image/jpeg", Ct))
            .ReturnsAsync((Guid id, string _, CancellationToken _) =>
                new PresignedPhotoMetaData("https://storage.example.test/signed", $"editorial-covers/uploads/{id:N}.jpg"));
        var controller = new EditorialCollectionCoverUploadsController(user.Object, _photos.Object, _storage.Object, _unit.Object);
        var request = new EditorialCoverPhotoRequest("cover.jpg", "image/jpeg", 20000, null, Guid.NewGuid());

        Assert.IsType<OkObjectResult>(await controller.Reserve(_collection, [request], Ct));
        var originalId = saved!.Id;
        var originalKey = saved.StorageKey;
        Assert.Equal(OwnerType.EditorialCollection, saved.OwnerType);
        Assert.Equal(_collection, saved.OwnerId);
        Assert.Equal(_actor, saved.EditorialUploadedById);
        Assert.IsType<OkObjectResult>(await controller.Reserve(_collection, [request], Ct));
        Assert.Equal(originalId, saved.Id);
        Assert.Equal(originalKey, saved.StorageKey);
        _photos.Verify(p => p.Add(It.IsAny<PhotoMetadata>()), Times.Once);
        _unit.Verify(u => u.SaveChangesAsync(Ct), Times.Once);
        Assert.IsType<ConflictObjectResult>(await controller.Reserve(_collection, [request with { SizeBytes = 30000 }], Ct));
        saved.CollectionCoverValidatedAtUtc = DateTime.UtcNow;
        Assert.IsType<ConflictObjectResult>(await controller.Reserve(_collection, [request], Ct));
    }

    [Fact]
    public async Task ReservationRequiresAnIdempotencyKeyAndFiniteNormalizedCrop()
    {
        var controller = new EditorialCollectionCoverUploadsController(Mock.Of<IUserContext>(), _photos.Object, _storage.Object, _unit.Object);
        var request = new EditorialCoverPhotoRequest("cover.jpg", "image/jpeg", 20000);
        Assert.IsType<BadRequestObjectResult>(await controller.Reserve(_collection, [request], Ct));
        Assert.IsType<BadRequestObjectResult>(await controller.Reserve(_collection,
            [request with { RequestId = Guid.NewGuid(), Crop = new(0, 0, double.NaN, 1) }], Ct));
        Assert.IsType<BadRequestObjectResult>(await controller.Reserve(_collection,
            [request with { RequestId = Guid.NewGuid(), Crop = new(0.7, 0, 0.6, 1) }], Ct));
        _photos.Verify(p => p.Add(It.IsAny<PhotoMetadata>()), Times.Never);
    }
}
