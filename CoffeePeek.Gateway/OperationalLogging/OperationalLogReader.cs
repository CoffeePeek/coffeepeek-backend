using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CoffeePeek.Shared.Web.Logging;

namespace CoffeePeek.Gateway.OperationalLogging;

public sealed class OperationalLogReader(IConfiguration configuration, TimeProvider clock)
{
    private static readonly Regex FileName = new(
        @"^(?<service>gateway|account|shops|moderation|media)-(?<day>\d{8})(?:_\d+)?\.jsonl$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly string directory =
        new OperationalLogArchive(configuration["OperationalLogs:Path"]).DirectoryPath;

    public Task<LogPage> SearchAsync(LogSearchParameters parameters, CancellationToken ct) =>
        ReadAsync(parameters, parameters.Page * parameters.PageSize,
            (parameters.Page - 1) * parameters.PageSize, parameters.PageSize, ct);

    public Task<LogPage> ExportAsync(LogSearchParameters parameters, CancellationToken ct) =>
        ReadAsync(parameters, 10_001, 0, 10_001, ct);

    private async Task<LogPage> ReadAsync(LogSearchParameters parameters, int keep, int offset, int take,
        CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var earliest = now.AddDays(-7);
        var from = parameters.From is { } requestedFrom && requestedFrom > earliest ? requestedFrom : earliest;
        var to = parameters.To ?? now;
        var retained = new PriorityQueue<(LogEntry Entry, long Sequence), (long Ticks, long Sequence)>();
        long sequence = 0;
        long total = 0;

        foreach (var path in Files(earliest))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await using var file = new FileStream(path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.SequentialScan);
                using var reader = new StreamReader(file, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                while (await reader.ReadLineAsync(ct) is { } line)
                {
                    ct.ThrowIfCancellationRequested();
                    // The writer bounds fields; ignore oversized/corrupt lines before JSON allocation.
                    if (line.Length > 262_144) continue;
                    LogEntry? entry;
                    try { entry = JsonSerializer.Deserialize<LogEntry>(line, JsonOptions); }
                    catch (JsonException) { continue; }
                    if (entry is null || !Matches(entry, path, parameters, from, to)) continue;

                    total++;
                    sequence++;
                    var ticks = entry.TimestampUtc.UtcDateTime.Ticks;
                    var priority = parameters.Ascending ? (-ticks, -sequence) : (ticks, sequence);
                    if (retained.Count < keep)
                        retained.Enqueue((entry, sequence), priority);
                    else if (retained.TryPeek(out _, out var worst) &&
                             Comparer<(long, long)>.Default.Compare(priority, worst) > 0)
                    {
                        retained.Dequeue();
                        retained.Enqueue((entry, sequence), priority);
                    }
                }
            }
            catch (IOException) { /* An active log can roll while it is being read. */ }
            catch (UnauthorizedAccessException) { /* Ignore unreadable files; no recursive logging. */ }
        }

        var ordered = parameters.Ascending
            ? retained.UnorderedItems.Select(x => x.Element)
                .OrderBy(x => x.Entry.TimestampUtc).ThenBy(x => x.Sequence)
            : retained.UnorderedItems.Select(x => x.Element)
                .OrderByDescending(x => x.Entry.TimestampUtc).ThenByDescending(x => x.Sequence);
        var items = ordered.Skip(offset).Take(take).Select(x => x.Entry).ToArray();
        var totalPages = total == 0 ? 0 : (total - 1) / parameters.PageSize + 1;
        return new LogPage(items, total, parameters.Page, parameters.PageSize, totalPages);
    }

    private IEnumerable<string> Files(DateTimeOffset earliest)
    {
        if (!Directory.Exists(directory)) return [];
        try
        {
            return Directory.EnumerateFiles(directory, "*.jsonl", SearchOption.TopDirectoryOnly)
                .Where(path => IsEligibleFile(path, earliest))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
        }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }

    private static bool IsEligibleFile(string path, DateTimeOffset earliest)
    {
        var file = new FileInfo(path);
        if (file.LinkTarget is not null) return false;
        var match = FileName.Match(file.Name);
        if (!match.Success || !DateOnly.TryParseExact(match.Groups["day"].Value, "yyyyMMdd", out var day))
            return false;
        return day >= DateOnly.FromDateTime(earliest.UtcDateTime);
    }

    private static bool Matches(LogEntry entry, string path, LogSearchParameters parameters,
        DateTimeOffset from, DateTimeOffset to)
    {
        if (entry.TimestampUtc == default || string.IsNullOrWhiteSpace(entry.Service) ||
            string.IsNullOrWhiteSpace(entry.Level) || entry.Category is null || entry.Message is null)
            return false;
        if (entry.TimestampUtc < from || entry.TimestampUtc > to) return false;
        if (entry.Level.Equals("Information", StringComparison.OrdinalIgnoreCase) &&
            OperationalLogNoise.IsRoutineInformation(entry.Category, entry.EventId))
            return false;
        var fileService = FileName.Match(Path.GetFileName(path)).Groups["service"].Value;
        if (!entry.Service.Equals(fileService, StringComparison.OrdinalIgnoreCase)) return false;
        if (parameters.Service is not null && !entry.Service.Equals(parameters.Service, StringComparison.OrdinalIgnoreCase))
            return false;
        if (parameters.Level is not null && !entry.Level.Equals(parameters.Level, StringComparison.OrdinalIgnoreCase))
            return false;
        if (parameters.Query is not null &&
            !Contains(entry.Message, parameters.Query) && !Contains(entry.Category, parameters.Query) &&
            !Contains(entry.Exception, parameters.Query) && !Contains(entry.CorrelationId, parameters.Query))
            return false;
        return true;
    }

    private static bool Contains(string? source, string value) =>
        source?.Contains(value, StringComparison.OrdinalIgnoreCase) == true;
}
