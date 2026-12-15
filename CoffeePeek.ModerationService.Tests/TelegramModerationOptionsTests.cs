using CoffeePeek.Moderation.Infrastructure;
using CoffeePeek.Moderation.Infrastructure.Notifications;
using Microsoft.Extensions.Options;

namespace CoffeePeek.ModerationService.Tests;

public class TelegramModerationOptionsTests
{
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("https://relay.example/telegram/sendMessage")]
    public void RelayUrl_OptionalHttpsEndpointIsAccepted(string relayUrl)
    {
        using var provider = CreateProvider(relayUrl);
        Assert.Equal(relayUrl, provider.GetRequiredService<IOptions<TelegramModerationOptions>>().Value.RelayUrl);
    }

    [Theory]
    [InlineData("http://relay.example/telegram/sendMessage")]
    [InlineData("/telegram/sendMessage")]
    [InlineData("https://user:secret@relay.example/telegram/sendMessage")]
    [InlineData("https://relay.example/telegram/sendMessage?token=secret")]
    [InlineData("https://relay.example/telegram/sendMessage#secret")]
    public void RelayUrl_UnsafeEndpointIsRejectedWithoutExposingIt(string relayUrl)
    {
        using var provider = CreateProvider(relayUrl);
        var error = Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<TelegramModerationOptions>>().Value);
        Assert.DoesNotContain(relayUrl, error.Message);
    }

    [Fact]
    public void TelegramClient_DoesNotFollowRedirectsToAnotherDestination()
    {
        using var provider = CreateProvider("https://relay.example/telegram/sendMessage");
        var handler = provider.GetRequiredService<IHttpMessageHandlerFactory>()
            .CreateHandler(nameof(TelegramModerationClient));
        while (handler is DelegatingHandler delegating)
            handler = delegating.InnerHandler!;
        Assert.False(Assert.IsType<SocketsHttpHandler>(handler).AllowAutoRedirect);
    }

    [Theory]
    [InlineData("http://admin.example", "/telegram")]
    [InlineData("https://admin.example?token=private", "")]
    [InlineData("https://admin.example", "//other.test")]
    [InlineData("https://admin.example", "/telegram?request=untrusted")]
    public void UnsafeMiniAppLinks_AreRejected(string admin, string path)
    {
        using var provider = CreateProvider("", admin, path);
        Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<TelegramModerationOptions>>().Value);
    }

    private static ServiceProvider CreateProvider(string relayUrl, string admin = "https://admin.test", string path = "")
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["YandexApiOptions:ApiKey"] = "test",
                ["TelegramModeration:BotToken"] = "123456:fake-test-token",
                ["TelegramModeration:ChatId"] = "-123",
                ["TelegramModeration:AdminBaseUrl"] = admin,
                ["TelegramModeration:MiniAppPath"] = path,
                ["TelegramModeration:RelayUrl"] = relayUrl
            }).Build());
        services.AddInfrastructure();
        return services.BuildServiceProvider();
    }
}
