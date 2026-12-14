using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace CoffeePeek.Account.Infrastructure.Newsletter;

public static class ResendWebhookVerifier
{
    // Svix signs the original bytes, not a parsed and re-serialized JSON object.
    public static bool Verify(string secret, string id, string timestamp, string signatures, byte[] raw, DateTimeOffset now)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 128 || !secret.StartsWith("whsec_", StringComparison.Ordinal) ||
            !long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) ||
            seconds < now.ToUnixTimeSeconds() - 300 || seconds > now.ToUnixTimeSeconds() + 300) return false;

        Span<byte> key = stackalloc byte[128];
        if (!Convert.TryFromBase64String(secret[6..], key, out var length) || length < 16) return false;
        using var mac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, key[..length]);
        mac.AppendData(Encoding.UTF8.GetBytes($"{id}.{timestamp}."));
        mac.AppendData(raw);
        var digest = mac.GetHashAndReset();
        Span<byte> signature = stackalloc byte[32];
        foreach (var item in signatures.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (item.StartsWith("v1,", StringComparison.Ordinal) &&
                Convert.TryFromBase64String(item[3..], signature, out var size) && size == digest.Length &&
                CryptographicOperations.FixedTimeEquals(signature, digest)) return true;
        return false;
    }
}
