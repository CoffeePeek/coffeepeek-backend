using System;
using System.Threading;
using System.Threading.Tasks;
using CoffeePeek.Account.Application.Features.Auth.OAuthLogin;
using CoffeePeek.Account.Domain.Entities.RoleAggregate;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Kernel.Exceptions;
using FluentAssertions;
using Moq;
using Xunit;

namespace CoffeePeek.Account.Application.Tests.Features.Auth.OAuth;

public class ExternalAuthServiceTests
{
    private readonly Mock<IQueryUserRepository> _queryRepoMock = new();
    private readonly Mock<IRoleRepository> _roleRepoMock = new();
    private readonly CancellationToken _ct = CancellationToken.None;

    private ExternalAuthService CreateSut() => new(_queryRepoMock.Object, _roleRepoMock.Object);

    public ExternalAuthServiceTests()
    {
        _roleRepoMock.Setup(r => r.GetRoleAsync(RoleConsts.User)).ReturnsAsync(Role.Create(RoleConsts.User));
        _queryRepoMock.Setup(r => r.IsUsernameUnique(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
    }

    [Fact]
    public async Task GetOrCreate_WhenFoundByProvider_ReturnsExistingUser()
    {
        var existingUser = DomainUser.CreateExternal("user@google.com", "google", "google_id_123");
        _queryRepoMock.Setup(r => r.GetByProvider("google", "google_id_123", _ct)).ReturnsAsync(existingUser);
        var result = await CreateSut().GetOrCreate("user@google.com", "google", "google_id_123", _ct);
        result.Account.Should().BeSameAs(existingUser);
        result.AccountCreated.Should().BeFalse();
        _queryRepoMock.Verify(r => r.GetByEmail(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _queryRepoMock.Verify(r => r.Add(It.IsAny<DomainUser>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetOrCreate_WhenFoundByConfirmedEmailNotProvider_ThrowsUnauthorizedException()
    {
        var existingUser = DomainUser.Register("user@example.com", "testuser", "hash", Role.Create("User"));
        existingUser.ConfirmEmail(existingUser.Credentials.EmailConfirmationToken!);
        _queryRepoMock.Setup(r => r.GetByProvider("google", "google_id", _ct)).ReturnsAsync((DomainUser?)null);
        _queryRepoMock.Setup(r => r.GetByEmail("user@example.com", _ct)).ReturnsAsync(existingUser);
        Func<Task> act = () => CreateSut().GetOrCreate("user@example.com", "google", "google_id", _ct);
        await act.Should().ThrowAsync<UnauthorizedException>();
        _queryRepoMock.Verify(r => r.Add(It.IsAny<DomainUser>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetOrCreate_WhenFoundByUnconfirmedEmail_ClaimsAccountClearsPasswordAndRevokesSessions()
    {
        var squatter = DomainUser.Register("user@example.com", "testuser", "squatter_hash", Role.Create("User"));
        squatter.AddSession("squatter_session", TimeSpan.FromDays(7), "device", "10.0.0.1");
        _queryRepoMock.Setup(r => r.GetByProvider("google", "google_id", _ct)).ReturnsAsync((DomainUser?)null);
        _queryRepoMock.Setup(r => r.GetByEmail("user@example.com", _ct)).ReturnsAsync(squatter);

        var (claimed, accountCreated) = await CreateSut().GetOrCreate("user@example.com", "google", "google_id", _ct);

        accountCreated.Should().BeFalse();

        claimed.Should().BeSameAs(squatter);
        claimed.Credentials.EmailConfirmed.Should().BeTrue();
        claimed.Credentials.HasPasswordAuth.Should().BeFalse();
        claimed.Credentials.OAuthProvider.Should().Be("google");
        claimed.Credentials.ProviderId.Should().Be("google_id");
        claimed.RefreshTokens.Should().OnlyContain(t => !t.IsActive);
        _queryRepoMock.Verify(r => r.Add(It.IsAny<DomainUser>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetOrCreate_WhenNotFound_CreatesNewUser()
    {
        _queryRepoMock.Setup(r => r.GetByProvider(It.IsAny<string>(), It.IsAny<string>(), _ct)).ReturnsAsync((DomainUser?)null);
        _queryRepoMock.Setup(r => r.GetByEmail(It.IsAny<string>(), _ct)).ReturnsAsync((DomainUser?)null);
        var result = await CreateSut().GetOrCreate("newuser@google.com", "google", "new_id", _ct);
        result.AccountCreated.Should().BeTrue();
        result.Account.Credentials.Email.Value.Should().Be("newuser@google.com");
        result.Account.Credentials.OAuthProvider.Should().Be("google");
        _queryRepoMock.Verify(r => r.Add(result.Account, _ct), Times.Once);
    }

    [Fact]
    public async Task GetOrCreate_WhenNotFound_AssignsUserRole()
    {
        _queryRepoMock.Setup(r => r.GetByProvider(It.IsAny<string>(), It.IsAny<string>(), _ct)).ReturnsAsync((DomainUser?)null);
        _queryRepoMock.Setup(r => r.GetByEmail(It.IsAny<string>(), _ct)).ReturnsAsync((DomainUser?)null);
        var result = await CreateSut().GetOrCreate("newuser@google.com", "google", "id", _ct);
        result.Account.Roles.Should().ContainSingle(r => r.Name == RoleConsts.User);
    }

    [Fact]
    public async Task GetOrCreate_WhenNotFoundAndRoleMissing_ThrowsApplicationException()
    {
        _queryRepoMock.Setup(r => r.GetByProvider(It.IsAny<string>(), It.IsAny<string>(), _ct)).ReturnsAsync((DomainUser?)null);
        _queryRepoMock.Setup(r => r.GetByEmail(It.IsAny<string>(), _ct)).ReturnsAsync((DomainUser?)null);
        _roleRepoMock.Setup(r => r.GetRoleAsync(RoleConsts.User)).ReturnsAsync((Role?)null);
        Func<Task> act = () => CreateSut().GetOrCreate("user@google.com", "google", "id", _ct);
        await act.Should().ThrowAsync<ApplicationException>();
    }

    [Fact]
    public async Task GetOrCreate_WhenNotFound_NewUserHasEmailConfirmed()
    {
        _queryRepoMock.Setup(r => r.GetByProvider(It.IsAny<string>(), It.IsAny<string>(), _ct)).ReturnsAsync((DomainUser?)null);
        _queryRepoMock.Setup(r => r.GetByEmail(It.IsAny<string>(), _ct)).ReturnsAsync((DomainUser?)null);
        var result = await CreateSut().GetOrCreate("user@google.com", "google", "id", _ct);
        result.Account.Credentials.EmailConfirmed.Should().BeTrue();
    }

    [Fact]
    public async Task GetOrCreate_WhenUsernameTaken_AllocatesUniqueSuffix()
    {
        _queryRepoMock.Setup(r => r.GetByProvider(It.IsAny<string>(), It.IsAny<string>(), _ct)).ReturnsAsync((DomainUser?)null);
        _queryRepoMock.Setup(r => r.GetByEmail(It.IsAny<string>(), _ct)).ReturnsAsync((DomainUser?)null);
        _queryRepoMock.SetupSequence(r => r.IsUsernameUnique(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false)
            .ReturnsAsync(true);

        var result = await CreateSut().GetOrCreate("newuser@google.com", "google", "new_id", _ct);

        result.Account.Username.Value.Should().StartWith("newuser");
        result.Account.Username.Value.Length.Should().BeInRange(3, 30);
        char.IsLetter(result.Account.Username.Value[0]).Should().BeTrue();
        result.Account.Username.Value.Should().NotBe("newuser");
        _queryRepoMock.Verify(r => r.Add(result.Account, _ct), Times.Once);
    }

    [Fact]
    public async Task GetOrCreate_WhenUsernameCannotBeAllocated_ThrowsDomainException()
    {
        _queryRepoMock.Setup(r => r.GetByProvider(It.IsAny<string>(), It.IsAny<string>(), _ct)).ReturnsAsync((DomainUser?)null);
        _queryRepoMock.Setup(r => r.GetByEmail(It.IsAny<string>(), _ct)).ReturnsAsync((DomainUser?)null);
        _queryRepoMock.Setup(r => r.IsUsernameUnique(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        Func<Task> act = () => CreateSut().GetOrCreate("newuser@google.com", "google", "new_id", _ct);

        await act.Should().ThrowAsync<DomainException>()
            .WithMessage("Could not allocate a unique username");
        _queryRepoMock.Verify(r => r.Add(It.IsAny<DomainUser>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
