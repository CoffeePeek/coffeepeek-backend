using CoffeePeek.Account.Domain.Entities.RoleAggregate;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Shared.Kernel.Exceptions;
using FluentAssertions;
using Xunit;

namespace CoffeePeek.Account.Domain.Tests;

public class UserDetailsTests
{
    private readonly User _user = User.Register("test@example.com", "testuser", "hash", Role.Create("User"));

    [Fact]
    public void UpdateDetails_NormalizesValues()
    {
        _user.UpdateDetails(" Санкт-Петербург ", "@coffee.peek", " coffee_peek ", "Peek1");

        Details().Should().Be(("Санкт-Петербург", "coffee.peek", "coffee_peek", "Peek1"));
    }

    [Fact]
    public void UpdateDetails_NullKeepsAndBlankClearsEachFieldSeparately()
    {
        _user.UpdateDetails("Минск", "insta", "thr", "tik");

        _user.UpdateDetails(null, "", null, "  ");
        Details().Should().Be(("Минск", null, "thr", null));

        _user.UpdateDetails("", null, "", null);
        Details().Should().Be((null, null, null, null));
    }

    [Theory]
    [InlineData("https://instagram.com/peek")]
    [InlineData("instagram.com/peek")]
    [InlineData("two words")]
    [InlineData("кофе")]
    [InlineData("@@peek")]
    [InlineData("@")]
    [InlineData("peek\nother")]
    [InlineData("a123456789012345678901234567890")]
    public void UpdateDetails_RejectsInvalidSocialNameAndChangesNothing(string name)
    {
        _user.UpdateDetails("Минск", "insta", "thr", "tik");

        var act = () => _user.UpdateDetails("Гродно", name, name, name);

        act.Should().Throw<ValidationException>().Which.Errors!.Keys.Should().Equal("instagram", "threads", "tiktok");
        Details().Should().Be(("Минск", "insta", "thr", "tik"));
    }

    [Theory]
    [InlineData("https://example.com/")]
    [InlineData("me@example.com")]
    [InlineData("123")]
    [InlineData("Минск\nГродно")]
    public void UpdateDetails_RejectsInvalidCity(string city)
    {
        var act = () => _user.UpdateDetails(city, null, null, null);

        act.Should().Throw<ValidationException>().Which.Errors!.Keys.Should().Equal("city");
    }

    [Fact]
    public void UpdateDetails_AcceptsLongestValuesOnly()
    {
        var name = new string('a', BusinessConstants.MaxSocialNameLength);
        _user.UpdateDetails(new string('М', BusinessConstants.MaxProfileCityLength), "@" + name, null, null);
        _user.Instagram.Should().Be(name);

        var act = () => _user.UpdateDetails(new string('М', BusinessConstants.MaxProfileCityLength + 1), null, null, null);
        act.Should().Throw<ValidationException>();
    }

    [Fact]
    public void ClaimByExternalProvider_ErasesDetailsOfTheUnconfirmedOwner()
    {
        _user.UpdateDetails("Минск", "insta", "thr", "tik");

        _user.ClaimUnconfirmedByExternalProvider("google", "google-sub-1");

        Details().Should().Be((null, null, null, null));
    }

    private (string?, string?, string?, string?) Details() => (_user.City, _user.Instagram, _user.Threads, _user.TikTok);
}
