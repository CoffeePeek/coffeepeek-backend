using System.Net;
using System.Net.Http.Json;
using CoffeePeek.Contract.Dtos.Avatars;
using CoffeePeek.Contract.Events;
using CoffeePeek.MediaService.Commands;
using CoffeePeek.MediaService.Configuration;
using CoffeePeek.MediaService.Consumers;
using CoffeePeek.MediaService.Controllers;
using CoffeePeek.MediaService.Data;
using CoffeePeek.MediaService.Events;
using CoffeePeek.MediaService.Handlers;
using CoffeePeek.MediaService.Repositories;
using CoffeePeek.MediaService.Services;
using CoffeePeek.MediaService.Services.Variants;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Extensions;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Response;
using Moq;
using SkiaSharp;

namespace CoffeePeek.MediaService.Tests;

public sealed class AvatarPhotoTests
{
    private const string UploadKey = "avatars/uploads/avatar.jpg";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly Guid owner = Guid.NewGuid();
    private readonly Mock<IPhotoRepository> photos = new(MockBehavior.Strict);
    private readonly Mock<IStorageService> storage = new(MockBehavior.Strict);
    private readonly Mock<IUnitOfWork> uow = new();

    [Fact]
    public async Task PresignOnlyRegistersPendingPhoto()
    {
        storage.Setup(s => s.GetPresignedUploadUrl("avatar.jpg", "image/jpeg", BucketType.User, Ct, "avatars/uploads"))
            .ReturnsAsync(new PresignedPhotoMetaData("https://storage.example.test/upload", UploadKey));
        PhotoMetadata? pending = null;
        photos.Setup(p => p.Add(It.IsAny<PhotoMetadata>())).Callback<PhotoMetadata>(photo => pending = photo);

        var response = await GenerateAvatarUploadHandler.Handle(new(128, "avatar.jpg", "image/jpeg", owner), storage.Object, photos.Object, Ct);

        Assert.NotNull(pending);
        Assert.Equal(PhotoStatus.Pending, pending.Status);
        Assert.Equal(UploadKey, response.Data.StorageKey);
        storage.Verify(s => s.GetPresignedUploadUrl("avatar.jpg", "image/jpeg", BucketType.User, Ct, "avatars/uploads"), Times.Once);
        storage.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ConfirmsVerifiedBytesOnceAndUsesDetectedContentType()
    {
        var photo = Pending();
        SetupLookup(UploadKey, photo);
        using var image = new SKBitmap(16, 16);
        image.Erase(SKColors.Coral);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 90);
        var bytes = encoded.ToArray();
        var finalKey = $"avatars/confirmed/{photo.Id:N}.png";
        storage.Setup(s => s.GetObjectSize(UploadKey, BucketType.User, Ct)).ReturnsAsync(bytes.Length);
        storage.Setup(s => s.GetObjectSize(finalKey, BucketType.User, Ct)).ReturnsAsync(bytes.Length);
        storage.Setup(s => s.CopyToAsync(UploadKey, BucketType.User, It.IsAny<Stream>(), Ct))
            .Returns((string _, BucketType _, Stream target, CancellationToken ct) => target.WriteAsync(bytes, ct).AsTask());
        storage.Setup(s => s.Put(finalKey, "image/png", It.IsAny<Stream>(), bytes.Length, BucketType.User, Ct))
            .Returns(async (string _, string _, Stream source, long _, BucketType _, CancellationToken ct) =>
            {
                using var stored = new MemoryStream();
                await source.CopyToAsync(stored, ct);
                Assert.Equal(bytes, stored.ToArray());
            });
        storage.Setup(s => s.MarkAsPermanent(finalKey, BucketType.User, Ct)).Returns(Task.CompletedTask);
        var handler = new ConfirmAvatarUploadHandler(photos.Object, storage.Object, uow.Object);

        var first = await handler.ConfirmAsync(new(UploadKey), owner, Ct);
        var second = await handler.ConfirmAsync(new(UploadKey), owner, Ct);

        Assert.True(first.IsSuccess);
        Assert.Equal(new ConfirmedAvatarDto(photo.Id, finalKey, photo.FileName, "image/png", bytes.Length), first.Data);
        Assert.Equal(first.Data, second.Data);
        Assert.Equal(UploadKey, photo.OriginalStorageKey);
        Assert.Equal(PhotoStatus.Confirmed, photo.Status);
        uow.Verify(x => x.SaveChangesAsync(Ct), Times.Once);
        storage.Verify(x => x.Put(finalKey, "image/png", It.IsAny<Stream>(), bytes.Length, BucketType.User, Ct), Times.Once);
    }

    [Fact]
    public async Task ConfirmationHttpEndpointReturnsMediaIdOnlyForTrustedOwner()
    {
        const string endpoint = "/internal/avatars/confirm";
        const string secret = "avatar-tests-gateway-secret-with-32-characters";
        var photo = Pending();
        photo.Status = PhotoStatus.Confirmed;
        photo.OriginalStorageKey = UploadKey;
        photo.StorageKey = AvatarPhotoStorageKey.Confirmed(photo.Id, "jpg");
        photos.Setup(p => p.AcquireClaimLocksAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mock.Of<IAsyncDisposable>());
        photos.Setup(p => p.GetClaimPhotosAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([photo]);
        storage.Setup(s => s.GetObjectSize(photo.StorageKey, BucketType.User, It.IsAny<CancellationToken>()))
            .ReturnsAsync(photo.SizeBytes);

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration["GatewayAuth:SecretKey"] = secret;
        builder.Services.AddHeaderUserContext(builder.Configuration);
        builder.Services.AddSingleton(photos.Object);
        builder.Services.AddSingleton(storage.Object);
        builder.Services.AddSingleton(uow.Object);
        builder.Services.AddScoped<ConfirmAvatarUploadHandler>();
        builder.Services.AddControllers().AddApplicationPart(typeof(InternalAvatarsController).Assembly);
        await using var app = builder.Build();
        app.MapControllers();
        await app.StartAsync(Ct);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        var request = new ConfirmAvatarUploadRequest(UploadKey);

        client.DefaultRequestHeaders.Add(GatewayHeaderConsts.XUserId, owner.ToString());
        using var untrusted = await client.PostAsJsonAsync(endpoint, request, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, untrusted.StatusCode);

        client.DefaultRequestHeaders.Add(GatewayHeaderConsts.XGatewayAuth, secret);
        using var confirmed = await client.PostAsJsonAsync(endpoint, request, Ct);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        var response = await confirmed.Content.ReadFromJsonAsync<Response<ConfirmedAvatarDto>>(Ct);
        Assert.Equal(new ConfirmedAvatarDto(photo.Id, photo.StorageKey, photo.FileName, photo.ContentType, photo.SizeBytes), response?.Data);

        client.DefaultRequestHeaders.Remove(GatewayHeaderConsts.XUserId);
        client.DefaultRequestHeaders.Add(GatewayHeaderConsts.XUserId, Guid.NewGuid().ToString());
        using var wrongOwner = await client.PostAsJsonAsync(endpoint, request, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, wrongOwner.StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(5242881)]
    public async Task MissingOrOversizedObjectLeavesUploadPending(int? bytes)
    {
        var photo = Pending();
        SetupLookup(UploadKey, photo);
        storage.Setup(s => s.GetObjectSize(UploadKey, BucketType.User, Ct)).ReturnsAsync((long?)bytes);

        var result = await new ConfirmAvatarUploadHandler(photos.Object, storage.Object, uow.Object)
            .ConfirmAsync(new(UploadKey), owner, Ct);

        Assert.Equal(400, result.StatusCode);
        Assert.Equal(PhotoStatus.Pending, photo.Status);
        uow.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task RejectsContentThatIsNotAnImage()
    {
        var photo = Pending();
        SetupLookup(UploadKey, photo);
        var bytes = "not an image"u8.ToArray();
        storage.Setup(s => s.GetObjectSize(UploadKey, BucketType.User, Ct)).ReturnsAsync(bytes.Length);
        storage.Setup(s => s.CopyToAsync(UploadKey, BucketType.User, It.IsAny<Stream>(), Ct))
            .Returns((string _, BucketType _, Stream target, CancellationToken ct) => target.WriteAsync(bytes, ct).AsTask());

        var result = await new ConfirmAvatarUploadHandler(photos.Object, storage.Object, uow.Object)
            .ConfirmAsync(new(UploadKey), owner, Ct);

        Assert.Equal(400, result.StatusCode);
        Assert.Equal(PhotoStatus.Pending, photo.Status);
        uow.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplayDeletesOnlyTheOldAvatarOnce(bool legacyAccountRow)
    {
        var old = Pending();
        old.Status = PhotoStatus.Confirmed;
        old.OriginalStorageKey = UploadKey;
        old.StorageKey = "avatars/confirmed/old.jpg";
        var current = Pending();
        current.StorageKey = "avatars/confirmed/current.jpg";
        current.Status = PhotoStatus.Confirmed;
        SetupLookup(old.StorageKey, old);
        photos.Setup(p => p.GetByStorageKeysAsync(owner, It.IsAny<IReadOnlyCollection<string>>(), Ct)).ReturnsAsync([old]);
        photos.Setup(p => p.LockPhotoForTransactionAsync(old.Id, Ct)).Returns(Task.CompletedTask);
        photos.Setup(p => p.GetByIdAsync(old.Id, Ct)).ReturnsAsync(old);
        storage.Setup(s => s.Delete(old.StorageKey, BucketType.User, Ct)).Returns(Task.CompletedTask);
        storage.Setup(s => s.Delete(UploadKey, BucketType.User, Ct)).Returns(Task.CompletedTask);
        var consumer = new PhotoReplacedHandler(photos.Object);
        var message = new AvatarReplacedEvent(owner, legacyAccountRow ? null : old.Id, old.StorageKey, current.Id);

        var deletion = Assert.IsType<DeletePhotoFromStorageEvent>(await consumer.Handle(message, Ct));
        Assert.Equal(old.Id, deletion.PhotoId);
        Assert.Null(await consumer.Handle(message, Ct));
        var delete = new DeletePhotoHandler(photos.Object, uow.Object, storage.Object, Mock.Of<IPhotoVariantQueue>());
        await delete.Handle(deletion, Ct);
        await delete.Handle(deletion, Ct);
        Assert.Null(await consumer.Handle(message, Ct));

        Assert.Equal(PhotoStatus.Deleted, old.Status);
        Assert.Equal(PhotoStatus.Confirmed, current.Status);
        storage.Verify(s => s.Delete(old.StorageKey, BucketType.User, Ct), Times.Once);
        storage.Verify(s => s.Delete(UploadKey, BucketType.User, Ct), Times.Once);
        var retry = await new ConfirmAvatarUploadHandler(photos.Object, storage.Object, uow.Object)
            .ConfirmAsync(new(old.StorageKey), owner, Ct);
        Assert.Equal(409, retry.StatusCode);
    }

    private PhotoMetadata Pending() => PhotoMetadata.Pending("avatar.jpg", "image/jpeg", UploadKey, 128, BucketType.User, OwnerType.User, owner);

    private void SetupLookup(string key, PhotoMetadata photo)
    {
        photos.Setup(p => p.AcquireClaimLocksAsync(owner, It.Is<IReadOnlyCollection<string>>(keys => keys.Contains(key)), Ct))
            .ReturnsAsync(Mock.Of<IAsyncDisposable>());
        photos.Setup(p => p.GetClaimPhotosAsync(owner, It.Is<IReadOnlyCollection<string>>(keys => keys.Contains(key)), Ct))
            .ReturnsAsync([photo]);
    }
}
