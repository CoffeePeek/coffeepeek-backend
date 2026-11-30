using System.Security.Cryptography;
using System.Text;
using CoffeePeek.Shops.Application.Features.EditorialCollections;
namespace CoffeePeek.Shops.Persistance.EditorialCollections;

internal static class EditorialCollectionCursor
{
    internal static string Encode(int offset, string context) => Convert.ToBase64String(Encoding.UTF8.GetBytes(
        offset + ":" + Signature(context))).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    internal static int Decode(string? cursor, string context)
    {
        if (cursor == null) return 0;
        try
        {
            if (cursor.Length > 200) throw new FormatException();
            var raw = cursor.Replace('-', '+').Replace('_', '/');
            var parts = Encoding.UTF8.GetString(Convert.FromBase64String(raw.PadRight((raw.Length + 3) / 4 * 4, '='))).Split(':');
            if (parts.Length != 2 || parts[1] != Signature(context) || !int.TryParse(parts[0], out var offset) || offset is < 0 or > 100000)
                throw new FormatException();
            return offset;
        }
        catch (FormatException) { throw new EditorialCollectionException("Invalid or outdated cursor.", 400, "INVALID_CURSOR"); }
    }

    private static string Signature(string context) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(context))).Substring(0, 24);
}
