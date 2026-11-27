using CoffeePeek.Account.Domain.Entities.RoleAggregate;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Shared.Kernel.Exceptions;
using Xunit;

namespace CoffeePeek.Account.Domain.Tests;

public sealed class UsernameSelectionTests
{
    [Fact]
    public void ExternalAccountRequiresExplicitChoiceButPasswordRegistrationDoesNot()
    {
        Assert.True(External().UsernameSelectionRequired);
        Assert.False(User.Register("basic@example.com", "Chosen", "test-hash", Role.Create("User")).UsernameSelectionRequired);
    }

    [Fact]
    public void FirstChoiceIsFreeAndNextThreeOrdinaryRenamesRemainAvailable()
    {
        var user = External();
        user.SelectUsername(Username.Create("Chosen"));
        Assert.False(user.UsernameSelectionRequired);
        Assert.Null(user.UsernameChangedAtUtc);
        Assert.Empty(user.UsernameChangeHistoryUtc);
        foreach (var name in new[] { "Second", "Third", "Fourth" }) user.UpdateUsername(Username.Create(name));
        Assert.Equal(3, user.UsernameChangeHistoryUtc.Length);
        Assert.Throws<ConflictException>(() => user.UpdateUsername(Username.Create("Fifth")));
    }

    [Fact]
    public void KeepingCurrentNameCompletesChoiceAndRetryDoesNotConsumeQuota()
    {
        var user = External();
        var original = user.Username;
        user.SelectUsername(original);
        user.SelectUsername(original);
        Assert.Equal(original, user.Username);
        Assert.False(user.UsernameSelectionRequired);
        Assert.Empty(user.UsernameChangeHistoryUtc);
    }

    [Fact]
    public void CompletedSelectionCannotBeUsedAsAnUnlimitedRenameEndpoint()
    {
        var user = External();
        user.SelectUsername(Username.Create("Chosen"));
        Assert.Throws<ConflictException>(() => user.SelectUsername(Username.Create("Different")));
        Assert.Equal("Chosen", user.Username.Value);
    }

    [Fact]
    public void ExistingProfileEditAlsoEstablishesExplicitChoiceWithoutResettingQuota()
    {
        var user = External();
        user.UpdateUsername(Username.Create("Chosen"));
        Assert.False(user.UsernameSelectionRequired);
        Assert.Single(user.UsernameChangeHistoryUtc);
        Assert.Throws<ConflictException>(() => user.SelectUsername(Username.Create("Different")));
    }

    [Fact]
    public void PasswordAccountLinkingDoesNotRequireAnotherNameChoice()
    {
        var user = User.Register("basic@example.com", "Chosen", "test-hash", Role.Create("User"));
        user.Credentials.LinkExternalProvider("GoogleProvider", "subject");
        Assert.False(user.UsernameSelectionRequired);
    }

    private static User External() => User.CreateExternal("generated@example.com", "GoogleProvider", "subject");
}
