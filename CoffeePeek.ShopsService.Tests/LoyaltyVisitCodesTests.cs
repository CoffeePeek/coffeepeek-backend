using System.Security.Cryptography;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Attribution;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Infrastructure.Loyalty;
using Microsoft.Extensions.Options;

namespace CoffeePeek.ShopsService.Tests;

public sealed class LoyaltyVisitCodesTests
{
    private static readonly DateTime Expiry = new(2026, 12, 27, 12, 1, 30, DateTimeKind.Utc);
    private readonly Guid shop = Guid.NewGuid();

    private static LoyaltyVisitCodes Codes(string? key) => new(new ConfigurationBuilder().AddInMemoryCollection(
        new Dictionary<string, string?> { ["Loyalty:PresentationKey"] = key }).Build(), Options.Create(new AttributionOptions()));
    private static LoyaltyVisitCodes Codes() => Codes(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));

    [Fact]
    public void PrintedCodeIsPermanentAndLinkOpensTheOrdinaryCheckIn()
    {
        var codes = Codes();
        var code = codes.Issue(LoyaltyCodePurpose.PrintedQr, null, shop);
        Assert.Equal(code, codes.Issue(LoyaltyCodePurpose.PrintedQr, null, shop));
        Assert.True(codes.Matches(code, LoyaltyCodePurpose.PrintedQr, out var expiry, shop));
        Assert.Null(expiry);
        Assert.Matches("^[A-Za-z0-9_-]{28}$", code);
        Assert.Equal("https://coffeepeek.by/coffee-shops/surf?checkin=1&qr=" + code, codes.Link("surf", code));
    }

    [Fact]
    public void CodeWorksOnlyForItsPurposeScopeExpiryAndKey()
    {
        var codes = Codes();
        var user = Guid.NewGuid();
        var code = codes.Issue(LoyaltyCodePurpose.PhoneQr, Expiry, shop, user);
        Assert.True(codes.Matches(code, LoyaltyCodePurpose.PhoneQr, out var expiry, shop, user));
        Assert.Equal(Expiry, expiry);
        Assert.False(codes.Matches(code, LoyaltyCodePurpose.PhoneVisit, out _, shop, user));
        Assert.False(codes.Matches(code, LoyaltyCodePurpose.PhoneQr, out _, Guid.NewGuid(), user));
        Assert.False(codes.Matches(code, LoyaltyCodePurpose.PhoneQr, out _, shop));
        Assert.False(Codes().Matches(code, LoyaltyCodePurpose.PhoneQr, out _, shop, user));
        for (var i = 0; i < code.Length; i++)
        {
            var forged = code[..i] + (code[i] == 'A' ? 'B' : 'A') + code[(i + 1)..];
            Assert.False(codes.Matches(forged, LoyaltyCodePurpose.PhoneQr, out _, shop, user));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("!!!!!!!!!!!!!!!!!!!!!!!!!!!!")]
    [InlineData("                            ")]
    [InlineData("ььььььььььььььььььььььььььь1")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public void GarbageIsSimplyNotACode(string code) =>
        Assert.False(Codes().Matches(code, LoyaltyCodePurpose.PrintedQr, out _, shop));

    [Fact]
    public void MissingKeyFailsClosed() => Assert.Throws<ServiceUnavailableException>(() =>
        Codes(null).Issue(LoyaltyCodePurpose.PrintedQr, null, shop));
}
