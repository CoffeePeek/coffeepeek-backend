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
        _user.UpdateDetails("Минск", "insta", "thr", "tele");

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
    [InlineData("a12345678901234567890123456789012")]
    public void UpdateDetails_RejectsInvalidSocialNameAndChangesNothing(string name)
    {
        _user.UpdateDetails("Минск", "insta", "thr", "tele");

        var act = () => _user.UpdateDetails("Гродно", name, name, name);

        act.Should().Throw<ValidationException>().Which.Errors!.Keys.Should().Equal("instagram", "threads", "telegram");
        Details().Should().Be(("Минск", "insta", "thr", "tele"));
    }

    [Theory]
    [InlineData("peek", true)]
    [InlineData("@Coffee_Peek1", true)]
    [InlineData("a1234567890123456789012345678901", true)]
    [InlineData("abc", false)]
    [InlineData("1peek", false)]
    [InlineData("_peek", false)]
    [InlineData("coffee.peek", false)]
    public void UpdateDetails_TelegramHasItsOwnRule(string name, bool valid)
    {
        var act = () => _user.UpdateDetails(null, null, null, name);

        if (!valid) act.Should().Throw<ValidationException>().Which.Errors!.Keys.Should().Equal("telegram");
        else
        {
            act.Should().NotThrow();
            _user.Telegram.Should().Be(name.TrimStart('@'));
        }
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
        _user.UpdateDetails("Минск", "insta", "thr", "tele");

        _user.ClaimUnconfirmedByExternalProvider("google", "google-sub-1");

        Details().Should().Be((null, null, null, null));
    }

    private (string?, string?, string?, string?) Details() => (_user.City, _user.Instagram, _user.Threads, _user.Telegram);
}
