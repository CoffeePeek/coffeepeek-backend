using System;
using System.Threading;
using System.Threading.Tasks;
using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Account.Application.Features.User.UpdateUserProfile.UpdateAvatar;
using CoffeePeek.Account.Domain.Entities;
using CoffeePeek.Account.Domain.Entities.PhotoMetadataAggregate;
using CoffeePeek.Account.Domain.Entities.RoleAggregate;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Contract.Dtos.Avatars;
using CoffeePeek.Contract.Events;
using CoffeePeek.Shared.Kernel.Exceptions;
using Moq;
using Xunit;
using AccountUser = CoffeePeek.Account.Domain.Entities.UserAggregate.User;

namespace CoffeePeek.Account.Application.Tests.Features.User.UpdateUserProfile.UpdateAvatar;

public sealed class UpdateUserAvatarRequestHandlerTest
{
    private const string UploadKey = "avatars/uploads/request.jpg";
    private readonly AccountUser user = AccountUser.Register("avatar@example.test", "AvatarTester", "hash", Role.Create("User"));
    private readonly Mock<IUserRepository> users = new();
    private readonly Mock<IPhotoMetadataRepository> photos = new();
    private readonly Mock<IAvatarUploadConfirmation> media = new(MockBehavior.Strict);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly ConfirmedAvatarDto confirmed = new(Guid.NewGuid(), "avatars/confirmed/actual.png", "media.png", "image/png", 128);

    public UpdateUserAvatarRequestHandlerTest()
    {
        users.Setup(repo => repo.GetById(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(user);
    }

    [Fact]
    public async Task UsesConfirmedMetadataAndReplacesByMediaId()
    {
        var previousId = Guid.NewGuid();
        user.UpdateAvatar(PhotoMetadata.Create("old.jpg", "image/jpeg", "old-key", 64, previousId));
        ConfirmUpload();

        var (response, message) = await Handle();

        Assert.Equal(confirmed.PhotoId, response.Data.MediaPhotoId);
        Assert.Equal(confirmed.StorageKey, response.Data.StorageKey);
        Assert.Equal(confirmed.ContentType, response.Data.ContentType);
        Assert.Equal(confirmed.FileName, response.Data.FileName);
        Assert.Equal(confirmed.SizeBytes, response.Data.SizeBytes);
        Assert.Equal(new AvatarReplacedEvent(user.Id, previousId, "old-key", confirmed.PhotoId), message);
        Assert.Same(response.Data, user.PhotoMetadata);
        photos.Verify(repo => repo.Add(response.Data), Times.Once);
    }

    [Fact]
    public async Task RepeatingCurrentUploadReturnsExistingAvatarAndEmitsNoEvent()
    {
        ConfirmUpload();
        var first = await Handle();
        var second = await Handle();

        Assert.Same(first.Response.Data, second.Response.Data);
        Assert.Null(first.Event);
        Assert.Null(second.Event);
        photos.Verify(repo => repo.Add(It.IsAny<PhotoMetadata>()), Times.Once);
    }

    [Fact]
    public async Task PreviouslyReplacedUploadCannotBeSelectedAgain()
    {
        var current = PhotoMetadata.Create("current.png", "image/png", "current", 100, Guid.NewGuid());
        user.UpdateAvatar(current);
        ConfirmUpload();
        photos.Setup(repo => repo.ExistsForMediaPhotoAsync(confirmed.PhotoId, Ct)).ReturnsAsync(true);

        var error = await Assert.ThrowsAsync<ConflictException>(() => Handle());

        Assert.Equal(409, error.StatusCode);
        Assert.Same(current, user.PhotoMetadata);
        photos.Verify(repo => repo.Add(It.IsAny<PhotoMetadata>()), Times.Never);
    }

    [Fact]
    public async Task UnconfirmedUploadLeavesPreviousAvatarUntouched()
    {
        var previous = PhotoMetadata.Create("old.png", "image/png", "old-key", 64);
        user.UpdateAvatar(previous);
        media.Setup(client => client.ConfirmAsync(user.Id, UploadKey, Ct))
            .ThrowsAsync(new ValidationException("Upload is incomplete."));

        await Assert.ThrowsAsync<ValidationException>(() => Handle());

        Assert.Same(previous, user.PhotoMetadata);
        photos.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task EmptyKeyDoesNotReachMedia()
    {
        await Assert.ThrowsAsync<ValidationException>(() => Handle(" "));
        media.VerifyNoOtherCalls();
        Assert.Null(user.PhotoMetadata);
    }

    [Fact]
    public async Task MissingUserDoesNotReachMedia()
    {
        users.Setup(repo => repo.GetById(user.Id, Ct)).ReturnsAsync((AccountUser?)null);

        await Assert.ThrowsAsync<NotFoundException>(() => Handle());

        media.VerifyNoOtherCalls();
    }

    private void ConfirmUpload() => media.Setup(client => client.ConfirmAsync(user.Id, UploadKey, Ct)).ReturnsAsync(confirmed);

    private Task<(CoffeePeek.Shared.Kernel.Response.UpdateEntityResponse<PhotoMetadata> Response, AvatarReplacedEvent? Event)> Handle(
        string key = UploadKey) => UpdateUserAvatarRequestHandler.Handle(
            new(user.Id, new("untrusted.jpg", "image/jpeg", key, 10)), users.Object, photos.Object, media.Object, Ct);
}
