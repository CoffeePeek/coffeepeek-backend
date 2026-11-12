using System.Globalization;
using System.Text.RegularExpressions;

namespace CoffeePeek.Shared.Web.Logging;

/// <summary>Locates service logs and removes files once they are older than seven days.</summary>
public sealed class OperationalLogArchive
{
    public static readonly TimeSpan Retention = TimeSpan.FromDays(7);
    public static readonly string[] Services = ["gateway", "account", "shops", "moderation", "media"];

    public string DirectoryPath { get; }

    public OperationalLogArchive(string? configuredPath)
    {
        var path = string.IsNullOrWhiteSpace(configuredPath)
            ? Path.Combine(LocalDataPath(), "CoffeePeek", "logs")
            : configuredPath;
        if (!Path.IsPathFullyQualified(path))
            throw new ArgumentException("OperationalLogs:Path must be an absolute path.", nameof(configuredPath));
        DirectoryPath = Path.GetFullPath(path);
    }

    public string GetFilePattern(string service)
    {
        ValidateService(service);
        return Path.Combine(DirectoryPath, $"{service}-.jsonl");
    }

    public int PruneExpiredFiles(string service, DateTimeOffset now)
    {
        ValidateService(service);
        if (!Directory.Exists(DirectoryPath))
            return 0;

        var removed = 0;
        foreach (var file in Directory.EnumerateFiles(DirectoryPath, $"{service}-*.jsonl", SearchOption.TopDirectoryOnly))
        {
            var name = Path.GetFileName(file);
            var match = Regex.Match(name,
                $"^{Regex.Escape(service)}-(?<day>[0-9]{{8}})(?:_[0-9]+)?\\.jsonl$",
                RegexOptions.CultureInvariant);
            if (!match.Success || !DateOnly.TryParseExact(match.Groups["day"].Value, "yyyyMMdd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var fileDay))
                continue;

            var cutoff = now.UtcDateTime - Retention;
            var expiredByDay = fileDay.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddDays(1) <= cutoff;
            if (!expiredByDay && File.GetLastWriteTimeUtc(file) >= cutoff)
                continue;

            File.Delete(file);
            removed++;
        }

        return removed;
    }

    private static string LocalDataPath()
    {
        var path = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return string.IsNullOrWhiteSpace(path) ? Path.GetTempPath() : path;
    }

    private static void ValidateService(string service)
    {
        if (!Services.Contains(service, StringComparer.Ordinal))
            throw new ArgumentOutOfRangeException(nameof(service), "Unknown operational log service.");
    }
}
