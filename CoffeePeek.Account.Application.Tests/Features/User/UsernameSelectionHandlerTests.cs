using System;
using System.Threading;
using System.Threading.Tasks;
using CoffeePeek.Account.Application.Features.User.SelectUsername;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Exceptions;
using Moq;
using Xunit;

namespace CoffeePeek.Account.Application.Tests.Features.User;

public sealed class UsernameSelectionHandlerTests
{
    [Fact]
    public async Task FirstChoicePersistsAndPublishesExistingRenameEvent()
    {
        var user = DomainUser.CreateExternal("generated@example.com", "GoogleProvider", "subject");
        var repository = Repository(user);
        var writes = new Mock<IUnitOfWork>();
        var (response, changed) = await SelectUsernameHandler.Handle(new(user.Id, "  Chosen  "),
            repository.Object, Names(), writes.Object, TestContext.Current.CancellationToken);
        Assert.Equal("Chosen", response.Data);
        Assert.Equal(user.Id, changed!.UserId);
        Assert.Equal("Chosen", changed.NewUserName);
        Assert.Empty(user.UsernameChangeHistoryUtc);
        Assert.False(user.UsernameSelectionRequired);
        writes.Verify(w => w.SaveChangesAsync(TestContext.Current.CancellationToken), Times.Once);
    }

    [Fact]
    public async Task SameNameConfirmationPersistsFlagButDoesNotPublishRename()
    {
        var user = DomainUser.CreateExternal("generated@example.com", "GoogleProvider", "subject");
        var repository = Repository(user);
        var writes = new Mock<IUnitOfWork>();
        var (_, changed) = await SelectUsernameHandler.Handle(new(user.Id, user.Username.Value),
            repository.Object, Names(), writes.Object, TestContext.Current.CancellationToken);
        Assert.Null(changed);
        Assert.False(user.UsernameSelectionRequired);
        writes.Verify(w => w.SaveChangesAsync(TestContext.Current.CancellationToken), Times.Once);

        await SelectUsernameHandler.Handle(new(user.Id, user.Username.Value), repository.Object, Names(),
            writes.Object, TestContext.Current.CancellationToken);
        writes.Verify(w => w.SaveChangesAsync(TestContext.Current.CancellationToken), Times.Once);
        await Assert.ThrowsAsync<ConflictException>(() => SelectUsernameHandler.Handle(new(user.Id, "Other"),
            repository.Object, Names(), writes.Object, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("ab")]
    [InlineData("1invalid")]
    [InlineData("invalid name")]
    public async Task ValidationIsServerOwnedAndInvalidChoiceLeavesStatePending(string username)
    {
        var user = DomainUser.CreateExternal("generated@example.com", "GoogleProvider", "subject");
        var repository = Repository(user);
        var writes = new Mock<IUnitOfWork>();
        await Assert.ThrowsAsync<DomainException>(() => SelectUsernameHandler.Handle(new(user.Id, username),
            repository.Object, Names(), writes.Object, TestContext.Current.CancellationToken));
        Assert.True(user.UsernameSelectionRequired);
        writes.Verify(w => w.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    private static Mock<IUserRepository> Repository(DomainUser user)
    {
        var repository = new Mock<IUserRepository>();
        repository.Setup(r => r.GetById(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        return repository;
    }

    [Fact]
    public async Task TakenNameDoesNotPersistOrConsumeInitialChoice()
    {
        var user = DomainUser.CreateExternal("generated@example.com", "GoogleProvider", "subject");
        var repository = Repository(user);
        var unavailable = new Mock<IQueryUserRepository>();
        unavailable.Setup(n => n.IsUsernameUnique("Taken", It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var writes = new Mock<IUnitOfWork>();
        var conflict = await Assert.ThrowsAsync<ConflictException>(() => SelectUsernameHandler.Handle(new(user.Id, "Taken"),
            repository.Object, unavailable.Object, writes.Object, TestContext.Current.CancellationToken));
        Assert.Equal("USERNAME_TAKEN", conflict.ErrorCode);
        Assert.True(user.UsernameSelectionRequired);
        Assert.Equal("generated", user.Username.Value);
        writes.Verify(w => w.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    private static IQueryUserRepository Names()
    {
        var names = new Mock<IQueryUserRepository>();
        names.Setup(n => n.IsUsernameUnique(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        return names.Object;
    }
}
