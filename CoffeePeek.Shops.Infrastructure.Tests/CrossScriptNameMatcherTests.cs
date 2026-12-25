using CoffeePeek.Shops.Persistance.Discovery;

namespace CoffeePeek.Shops.Infrastructure.Tests;

public sealed class CrossScriptNameMatcherTests
{
    [Theory]
    [InlineData("варка", "VARKA")]
    [InlineData("параграф", "Paragraph Coffee")]
    [InlineData("лавацца", "Lavazza")]
    [InlineData("киткап", "Kitcup")]
    [InlineData("стори", "Stories")]
    [InlineData("сториз", "Stories")]
    [InlineData("клауд", "Cloud9")]
    [InlineData("соул", "Soul Coffee")]
    [InlineData("маркони", "Marconi")]
    [InlineData("марконі", "Marconi")]
    [InlineData("паул", "Paul")]
    [InlineData("веро", "Véro")]
    [InlineData("роаст", "Vital Roast")]
    [InlineData("чайкофф", "Chaikoff")]
    [InlineData("zerno", "Кирпич и Зерно")]
    [InlineData("korica", "КОРИЦА")]
    [InlineData("lauka", "Лаўка")]
    [InlineData("маркс coffee", "Marks Coffee Roasters")]
    [InlineData("варка", "Varka 🌿")]
    [InlineData("варка 🌿", "🌿Varka")]
    public void NamesAreFoundInTheOtherAlphabet(string query, string name) =>
        Assert.True(CrossScriptNameMatcher.Matches(query, name));

    [Theory]
    [InlineData("паул", "Пауза")]
    [InlineData("starbuks", "Starbucks")]
    [InlineData("ва", "VARKA")]
    [InlineData("варка", "Lavazza")]
    [InlineData("роаст", "Rocket Coffee")]
    [InlineData("варка минск", "Varka")]
    [InlineData("123456", "Мир23")]
    [InlineData("", "Varka")]
    [InlineData("завтрак", "Kavka")]
    [InlineData("starbuks", "Varka 🌿")]
    public void OtherNamesSameAlphabetTyposAndShortQueriesAreNot(string query, string name) =>
        Assert.False(CrossScriptNameMatcher.Matches(query, name));
}
