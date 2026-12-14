using CoffeeShop.Moderation.Persistence.Repositories;
using FluentAssertions;

namespace CoffeePeek.ModerationService.Tests;

public class ModerationTextSearchTests
{
    [Fact]
    public void ToILikeContainsPattern_EscapesWildcards()
    {
        ModerationTextSearch.ToILikeContainsPattern("100%").Should().Be("%100\\%%");
        ModerationTextSearch.ToILikeContainsPattern("a_b").Should().Be("%a\\_b%");
    }
}
