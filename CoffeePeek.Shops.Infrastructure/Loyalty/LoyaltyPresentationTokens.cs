using System.Security.Cryptography;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using Microsoft.Extensions.Configuration;

namespace CoffeePeek.Shops.Infrastructure.Loyalty;

/// <summary>A dedicated private PRF key plus a random server nonce gives repeatable, opaque tokens without storing bearer credentials.</summary>
public sealed class LoyaltyPresentationTokens(IConfiguration configuration) : ILoyaltyPresentationTokens
{
    public string Mint(Guid presentationId)
    {
        return Convert.ToHexString(Sign(configuration, presentationId.ToByteArray()));
    }

    internal static byte[] Sign(IConfiguration configuration, ReadOnlySpan<byte> message)
    {
        Span<byte> key = stackalloc byte[32];
        var encoded = configuration["Loyalty:PresentationKey"];
        if (encoded is null || !Convert.TryFromBase64String(encoded, key, out var length) || length != key.Length)
            throw new ServiceUnavailableException("Presentation key is unavailable.", "TEMPORARILY_UNAVAILABLE");
        try { return HMACSHA256.HashData(key, message); }
        finally { CryptographicOperations.ZeroMemory(key); }
    }
}
