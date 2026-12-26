using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Security.Cryptography;
using CoffeePeek.Shops.Application.Features.Attribution;
using CoffeePeek.Shops.Application.Features.Loyalty;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace CoffeePeek.Shops.Infrastructure.Loyalty;

/// <summary>Purpose, expiry and a truncated HMAC over the scope: 28 URL-safe characters, so the QR stays easy to scan.</summary>
public sealed class LoyaltyVisitCodes(IConfiguration configuration, IOptions<AttributionOptions> site) : ILoyaltyVisitCodes
{
    private const int HeaderLength = 5;
    private const int Length = HeaderLength + 16;

    public string Issue(LoyaltyCodePurpose purpose, DateTime? expiresAtUtc, params Guid[] scope)
    {
        var seconds = expiresAtUtc is { } expiry ? checked((uint)new DateTimeOffset(expiry).ToUnixTimeSeconds()) : 0;
        return Base64Url.EncodeToString(Build(purpose, seconds, scope));
    }

    public bool Matches(string code, LoyaltyCodePurpose purpose, out DateTime? expiresAtUtc, params Guid[] scope)
    {
        expiresAtUtc = null;
        Span<byte> actual = stackalloc byte[Length];
        if (code.Length != Base64Url.GetEncodedLength(Length) ||
            Base64Url.DecodeFromChars(code, actual, out _, out var written) != OperationStatus.Done || written != Length)
            return false;
        var seconds = BinaryPrimitives.ReadUInt32BigEndian(actual[1..]);
        if (!CryptographicOperations.FixedTimeEquals(actual, Build(purpose, seconds, scope))) return false;
        if (seconds != 0) expiresAtUtc = DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
        return true;
    }

    public string Link(string shop, string code) =>
        $"{site.Value.PublicBaseUrl.TrimEnd('/')}/coffee-shops/{Uri.EscapeDataString(shop)}?checkin=1&qr={code}";

    private byte[] Build(LoyaltyCodePurpose purpose, uint seconds, Guid[] scope)
    {
        var context = "coffeepeek-loyalty-visit-v1"u8;
        var message = new byte[context.Length + HeaderLength + scope.Length * 16];
        context.CopyTo(message);
        var header = message.AsSpan(context.Length, HeaderLength);
        header[0] = (byte)purpose;
        BinaryPrimitives.WriteUInt32BigEndian(header[1..], seconds);
        for (var i = 0; i < scope.Length; i++)
            scope[i].TryWriteBytes(message.AsSpan(context.Length + HeaderLength + i * 16));
        var code = new byte[Length];
        header.CopyTo(code);
        LoyaltyPresentationTokens.Sign(configuration, message).AsSpan(0, Length - HeaderLength).CopyTo(code.AsSpan(HeaderLength));
        return code;
    }
}
