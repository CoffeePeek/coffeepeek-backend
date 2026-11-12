using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CoffeePeek.Shared.Web.Logging;

namespace CoffeePeek.Gateway.OperationalLogging;

public sealed class OperationalLogReader(OperationalLogArchive archive, LogResolutionStore resolutions,
    TimeProvider clock)
{
    private static readonly Regex FileName = new(
        @"^(?<service>gateway|account|shops|moderation|media)-(?<day>\d{8})(?:_\d+)?\.jsonl$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public Task<LogPage> SearchAsync(LogSearchParameters parameters, CancellationToken ct) =>
        ReadAsync(parameters, parameters.Page * parameters.PageSize,
            (parameters.Page - 1) * parameters.PageSize, parameters.PageSize, ct);

    public Task<LogPage> ExportAsync(LogSearchParameters parameters, CancellationToken ct) =>
        ReadAsync(parameters, 10_001, 0, 10_001, ct);

    public async Task<bool> ContainsErrorsAsync(IReadOnlyCollection<string> ids, CancellationToken ct)
    {
        var remaining = ids.ToHashSet(StringComparer.Ordinal);
        var files = ids.Select(id => id[..id.IndexOf(':')]).ToHashSet(StringComparer.Ordinal);
        var now = clock.GetUtcNow();
        var earliest = now - OperationalLogArchive.Retention;
        foreach (var path in Files(earliest))
        {
            var name = Path.GetFileName(path);
            if (!files.Contains(name)) continue;
            await foreach (var (entry, number, line) in ReadFileAsync(path, ct))
            {
                if (!MatchesArchive(entry, name, earliest, now) || !entry.IsError())
                    continue;
                remaining.Remove(LogEntryId.Create(name, number, line));
                if (remaining.Count == 0)
                    return true;
            }
        }

        return false;
    }

    private async Task<LogPage> ReadAsync(LogSearchParameters parameters, int keep, int offset, int take,
        CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var earliest = now - OperationalLogArchive.Retention;
        var from = parameters.From is { } requestedFrom && requestedFrom > earliest ? requestedFrom : earliest;
        var to = parameters.To is { } requestedTo && requestedTo < now ? requestedTo : now;
        var snapshot = await resolutions.ReadAsync(ct);
        var retained = new PriorityQueue<(LogEntry Entry, long Sequence), (long Ticks, long Sequence)>();
        long sequence = 0;
        long total = 0;

        foreach (var path in Files(earliest))
        {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileName(path);
            await foreach (var (entry, number, line) in ReadFileAsync(path, ct))
            {
                if (!MatchesArchive(entry, name, from, to) || !MatchesFilters(entry, parameters)) continue;

                var id = entry.IsError() ? LogEntryId.Create(name, number, line) : null;
                var resolution = id is not null && snapshot.TryGetValue(id, out var resolved) ? resolved : null;
                if (parameters.Resolution is "open" && (id is null || resolution is not null) ||
                    parameters.Resolution is "resolved" && resolution is null)
                    continue;

                var result = entry with { Id = id, Resolution = resolution };
                total++;
                sequence++;
                var ticks = entry.TimestampUtc.UtcDateTime.Ticks;
                var priority = parameters.Ascending ? (-ticks, -sequence) : (ticks, sequence);
                if (retained.Count < keep)
                    retained.Enqueue((result, sequence), priority);
                else if (retained.TryPeek(out _, out var worst) &&
                         Comparer<(long, long)>.Default.Compare(priority, worst) > 0)
                {
                    retained.Dequeue();
                    retained.Enqueue((result, sequence), priority);
                }
            }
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

    private static async IAsyncEnumerable<(LogEntry Entry, long Number, string Line)> ReadFileAsync(
        string path, [EnumeratorCancellation] CancellationToken ct)
    {
        FileStream file;
        try
        {
            file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                64 * 1024, FileOptions.SequentialScan);
        }
        catch (IOException) { yield break; } // An active log can roll.
        catch (UnauthorizedAccessException) { yield break; }

        await using (file)
        using (var reader = new StreamReader(file, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
        {
            long number = 0;
            while (true)
            {
                string? line;
                try { line = await reader.ReadLineAsync(ct); }
                catch (IOException) { yield break; }
                if (line is null) yield break;
                number++;
                if (line.Length > 262_144) continue;
                LogEntry? entry;
                try { entry = JsonSerializer.Deserialize<LogEntry>(line, JsonOptions); }
                catch (JsonException) { continue; }
                if (entry is not null)
                    yield return (entry, number, line);
            }
        }
    }

    private IEnumerable<string> Files(DateTimeOffset earliest)
    {
        var directory = archive.DirectoryPath;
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

    private static bool MatchesArchive(LogEntry entry, string fileName, DateTimeOffset from, DateTimeOffset to)
    {
        if (entry.TimestampUtc == default || string.IsNullOrWhiteSpace(entry.Service) ||
            string.IsNullOrWhiteSpace(entry.Level) || entry.Category is null || entry.Message is null)
            return false;
        if (entry.TimestampUtc < from || entry.TimestampUtc > to) return false;
        if (entry.Level.Equals("Information", StringComparison.OrdinalIgnoreCase) &&
            OperationalLogNoise.IsRoutineInformation(entry.Category, entry.EventId))
            return false;
        var fileService = fileName.AsSpan(0, fileName.IndexOf('-'));
        return entry.Service.AsSpan().Equals(fileService, StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchesFilters(LogEntry entry, LogSearchParameters parameters)
    {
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
