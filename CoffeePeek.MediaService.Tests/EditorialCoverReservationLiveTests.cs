using CoffeePeek.Contract.Dtos.EditorialCollections;
using CoffeePeek.MediaService.Controllers;
using CoffeePeek.MediaService.Data;
using CoffeePeek.MediaService.Repositories;
using CoffeePeek.MediaService.Responses;
using CoffeePeek.MediaService.Services;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shared.Persistence.Data;
using CoffeePeek.Testing;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace CoffeePeek.MediaService.Tests;

[Trait("Category", LivePostgresServer.Category)]
public sealed class EditorialCoverReservationLiveTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ConcurrentRepeatedReservationPersistsOneServiceOwnedUploadAndRejectsChangedPayload()
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        var connection = await LivePostgresServer.CreateDatabaseAsync("editorialupload", Ct);
        try
        {
            var options = new DbContextOptionsBuilder<MediaDbContext>().UseNpgsql(connection).Options;
            await using var first = new MediaDbContext(options);
            await first.Database.MigrateAsync(Ct);
            await using var second = new MediaDbContext(options);
            var actor = Guid.NewGuid();
            var collection = Guid.NewGuid();
            var request = new EditorialCoverPhotoRequest("cover.jpg", "image/jpeg", 20000, null, Guid.NewGuid());
            var storage = new Mock<IStorageService>();
            var arrived = 0;
            var simultaneous = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            storage.Setup(s => s.GetEditorialCoverUploadUrlAsync(It.IsAny<Guid>(), "image/jpeg", Ct))
                .Returns(async (Guid id, string _, CancellationToken ct) =>
                {
                    if (Interlocked.Increment(ref arrived) == 2) simultaneous.TrySetResult();
                    await simultaneous.Task.WaitAsync(ct);
                    return new PresignedPhotoMetaData("https://storage.example.test/signed", $"editorial-covers/uploads/{id:N}.jpg");
                });
            var user = new Mock<IUserContext>();
            user.Setup(u => u.GetUserIdOrThrow()).Returns(actor);
            var controller1 = new EditorialCollectionCoverUploadsController(user.Object, new PhotoRepository(first),
                storage.Object, new UnitOfWork<MediaDbContext>(first));
            var controller2 = new EditorialCollectionCoverUploadsController(user.Object, new PhotoRepository(second),
                storage.Object, new UnitOfWork<MediaDbContext>(second));

            var responses = await Task.WhenAll(controller1.Reserve(collection, [request], Ct), controller2.Reserve(collection, [request], Ct));

            var reservations = responses.Select(r => Assert.IsType<Response<List<GenerateUploadUrlResponse>>>(Assert.IsType<OkObjectResult>(r).Value).Data.Single()).ToArray();
            Assert.Equal(reservations[0].PhotoId, reservations[1].PhotoId);
            Assert.Equal(reservations[0].StorageKey, reservations[1].StorageKey);
            await using var read = new MediaDbContext(options);
            var saved = Assert.Single(await read.Photos.AsNoTracking().ToArrayAsync(Ct));
            Assert.Equal(OwnerType.EditorialCollection, saved.OwnerType);
            Assert.Equal(collection, saved.OwnerId);
            Assert.Equal(collection, saved.CollectionId);
            Assert.Equal(actor, saved.EditorialUploadedById);
            Assert.Equal(PhotoStatus.Pending, saved.Status);
            Assert.IsType<ConflictObjectResult>(await controller2.Reserve(collection, [request with { SizeBytes = 30000 }], Ct));
            Assert.Equal(1, await read.Photos.CountAsync(Ct));
        }
        finally { await LivePostgresServer.DropDatabaseAsync(connection); }
    }
}
