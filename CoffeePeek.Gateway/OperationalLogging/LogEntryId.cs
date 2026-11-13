using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace CoffeePeek.Gateway.OperationalLogging;

internal static partial class LogEntryId
{
    public static string Create(string fileName, long lineNumber, string line) =>
        string.Create(CultureInfo.InvariantCulture,
            $"{fileName}:{lineNumber}:{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(line)))}");

    public static bool IsValid(string? id) =>
        id is { Length: <= 128 } && IdPattern().IsMatch(id);

    [GeneratedRegex(@"\A(?:gateway|account|shops|moderation|media)-[0-9]{8}(?:_[0-9]+)?\.jsonl:[1-9][0-9]*:[0-9a-f]{64}\z",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex IdPattern();
}
