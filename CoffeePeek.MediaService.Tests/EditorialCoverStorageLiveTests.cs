using System.Net;
using System.Net.Http.Headers;
using CoffeePeek.Contract.Dtos.EditorialCollections;
using CoffeePeek.MediaService.Configuration;
using CoffeePeek.MediaService.Consumers;
using CoffeePeek.MediaService.Controllers;
using CoffeePeek.MediaService.Data;
using CoffeePeek.MediaService.Handlers;
using CoffeePeek.MediaService.Repositories;
using CoffeePeek.MediaService.Responses;
using CoffeePeek.MediaService.Services;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shared.Persistence.Data;
using CoffeePeek.Testing;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Minio.DataModel.Args;
using Moq;
using SkiaSharp;

namespace CoffeePeek.MediaService.Tests;

public sealed class EditorialCoverStorageLiveTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Category", "LiveMinio")]
    [Trait("Category", LivePostgresServer.Category)]
    public async Task RealReservationUploadClaimAndProtectedVariantsRemainPrivateAndImmutable()
    {
        var endpoint = Environment.GetEnvironmentVariable("COFFEEPEEK_LIVE_MINIO");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(endpoint), "Set COFFEEPEEK_LIVE_MINIO and dedicated test credentials.");
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        var access = Environment.GetEnvironmentVariable("COFFEEPEEK_LIVE_MINIO_ACCESS_KEY");
        var secret = Environment.GetEnvironmentVariable("COFFEEPEEK_LIVE_MINIO_SECRET_KEY");
        Assert.False(string.IsNullOrWhiteSpace(access), "Test MinIO access key is required.");
        Assert.False(string.IsNullOrWhiteSpace(secret), "Test MinIO secret key is required.");
        var connection = await LivePostgresServer.CreateDatabaseAsync("editorialstorage", Ct);
        var bucket = "cp-editorial-test-" + Guid.NewGuid().ToString("N");
        using var client = MinioClients.Create(endpoint!, access!, secret!);
        using var storage = new MinIOStorageService(new MinIOOptions { CheckInBucketName = bucket }, client);
        var keys = new List<string>();
        var created = false;
        try
        {
            await storage.EnsureCheckInBucketPrivateAsync(Ct);
            created = true;
            await using var db = new MediaDbContext(new DbContextOptionsBuilder<MediaDbContext>().UseNpgsql(connection).Options);
            await db.Database.MigrateAsync(Ct);
            var photos = new PhotoRepository(db);
            var unit = new UnitOfWork<MediaDbContext>(db);
            var actor = Guid.NewGuid();
            var collection = Guid.NewGuid();
            var user = new Mock<IUserContext>();
            user.Setup(u => u.GetUserIdOrThrow()).Returns(actor);
            user.Setup(u => u.GetUserId()).Returns(actor);
            var uploadController = new EditorialCollectionCoverUploadsController(user.Object, photos, storage, unit);
            var bytes = Image(SKColors.SaddleBrown);
            var request = new EditorialCoverPhotoRequest("source.png", "image/png", bytes.LongLength, null, Guid.NewGuid());
            var reservation = Payload(await uploadController.Reserve(collection, [request], Ct));
            keys.AddRange([reservation.StorageKey, EditorialCoverStorageKey.Source(reservation.PhotoId),
                EditorialCoverStorageKey.Card(reservation.PhotoId), EditorialCoverStorageKey.Thumbnail(reservation.PhotoId)]);
            var repeated = Payload(await uploadController.Reserve(collection, [request], Ct));
            Assert.Equal(reservation.PhotoId, repeated.PhotoId);
            Assert.Equal(reservation.StorageKey, repeated.StorageKey);
            Assert.Equal(1, await db.Photos.CountAsync(Ct));
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            await UploadAsync(http, reservation.UploadUrl, bytes);

            var objects = new EditorialCoverObjects(storage);
            var claims = new ClaimEditorialCollectionCoverHandler(photos, objects, unit);
            var claimed = await claims.ClaimAsync(new(collection, reservation.StorageKey), actor, Ct);
            Assert.True(claimed.IsSuccess, claimed.Message);
            var photo = await db.Photos.SingleAsync(Ct);
            Assert.Equal(OwnerType.EditorialCollection, photo.OwnerType);
            Assert.Equal(collection, photo.OwnerId);
            Assert.Equal(actor, photo.EditorialUploadedById);
            Assert.Equal(PhotoStatus.Pending, photo.Status);
            Assert.Equal(bytes, await objects.ReadAsync(EditorialCoverStorageKey.Source(photo.Id), Ct));
            await UploadAsync(http, reservation.UploadUrl, Image(SKColors.Red));
            Assert.True((await claims.ClaimAsync(new(collection, reservation.StorageKey), actor, Ct)).IsSuccess);
            Assert.Equal(bytes, await objects.ReadAsync(EditorialCoverStorageKey.Source(photo.Id), Ct));
            await new EditorialCollectionCoverAttachedHandler(photos, objects, unit).Handle(new(collection, photo.Id), Ct);
            Assert.Equal(PhotoStatus.Confirmed, photo.Status);

            var state = new CheckInStorageState(TimeProvider.System);
            state.MarkVerified(TimeProvider.System.GetTimestamp());
            using var reader = new CheckInPhotoReader(MinioClients.Create(endpoint!, access!, secret!), bucket, state);
            var gatewaySecret = new string('s', 32);
            foreach (var variant in new[] { "source", "card", "thumbnail" })
            {
                var context = new DefaultHttpContext();
                using var output = new MemoryStream();
                context.Response.Body = output;
                var controller = new InternalEditorialCollectionCoversController(claims, db, reader, user.Object,
                    Options.Create(new GatewayAuthOptions { SecretKey = gatewaySecret }))
                { ControllerContext = new() { HttpContext = context } };
                context.Request.Headers[GatewayHeaderConsts.XGatewayAuth] = gatewaySecret;
                Assert.IsType<EmptyResult>(await controller.Download(collection, photo.Id, Ct, variant));
                if (variant == "source") Assert.Equal(bytes, output.ToArray());
                else
                {
                    using var decoded = SKBitmap.Decode(output.ToArray());
                    Assert.NotNull(decoded);
                    Assert.Equal(1.5, (double)decoded.Width / decoded.Height, 3);
                    Assert.True(decoded.Width <= (variant == "thumbnail" ? 360 : 1200));
                }
                using var anonymous = await http.GetAsync($"{endpoint!.TrimEnd('/')}/{bucket}/{EditorialCoverStorageKey.Variant(photo.Id, variant)}", Ct);
                Assert.Equal(HttpStatusCode.Forbidden, anonymous.StatusCode);
            }
            Assert.True(await storage.IsCheckInBucketPrivateAsync(Ct));
        }
        finally
        {
            try
            {
                if (created)
                {
                    using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                    foreach (var key in keys) await client.RemoveObjectAsync(new RemoveObjectArgs().WithBucket(bucket).WithObject(key), cleanup.Token);
                    await client.RemoveBucketAsync(new RemoveBucketArgs().WithBucket(bucket), cleanup.Token);
                }
            }
            finally { await LivePostgresServer.DropDatabaseAsync(connection); }
        }
    }

    private static GenerateUploadUrlResponse Payload(IActionResult response) =>
        Assert.IsType<Response<List<GenerateUploadUrlResponse>>>(Assert.IsType<OkObjectResult>(response).Value).Data.Single();

    private static async Task UploadAsync(HttpClient client, string url, byte[] bytes)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, url) { Content = new ByteArrayContent(bytes) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        request.Headers.TryAddWithoutValidation("x-amz-tagging", "is_permanent=False");
        using var result = await client.SendAsync(request, Ct);
        Assert.True(result.IsSuccessStatusCode, $"Presigned PUT status {(int)result.StatusCode}.");
    }

    private static byte[] Image(SKColor color)
    {
        using var bitmap = new SKBitmap(600, 900);
        bitmap.Erase(color);
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 90);
        return encoded.ToArray();
    }
}
