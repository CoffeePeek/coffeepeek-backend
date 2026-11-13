using System.Globalization;
using Microsoft.Extensions.Primitives;

namespace CoffeePeek.Gateway.OperationalLogging;

public sealed record LogSearchParameters(
    string? Service,
    string? Level,
    string? Query,
    DateTimeOffset? From,
    DateTimeOffset? To,
    bool Ascending,
    int Page,
    int PageSize,
    string? Resolution)
{
    private static readonly HashSet<string> Services =
        ["gateway", "account", "shops", "moderation", "media"];

    private static readonly HashSet<string> Levels =
        new(StringComparer.OrdinalIgnoreCase) { "Information", "Warning", "Error", "Fatal" };

    public static bool TryParse(IQueryCollection query, out LogSearchParameters? parameters, out string? error)
    {
        parameters = null;
        error = null;

        if (!Single(query, "service", out var service) ||
            !Single(query, "level", out var level) ||
            !Single(query, "q", out var text) ||
            !Single(query, "from", out var fromText) ||
            !Single(query, "to", out var toText) ||
            !Single(query, "sort", out var sort) ||
            !Single(query, "page", out var pageText) ||
            !Single(query, "pageSize", out var pageSizeText) ||
            !Single(query, "resolution", out var resolution))
        {
            error = "Each filter may be supplied only once.";
            return false;
        }

        if (service is not null)
        {
            service = service.Trim().ToLowerInvariant();
            if (!Services.Contains(service))
            {
                error = "Unknown service.";
                return false;
            }
        }

        if (level is not null && !Levels.Contains(level.Trim()))
        {
            error = "Level must be Information, Warning, Error, or Fatal.";
            return false;
        }

        resolution = resolution?.Trim().ToLowerInvariant();
        if (resolution is not (null or "open" or "resolved"))
        {
            error = "Resolution must be open or resolved.";
            return false;
        }

        text = text?.Trim();
        if (text?.Length > 200)
        {
            error = "Search text must be at most 200 characters.";
            return false;
        }

        if (!Date(fromText, out var from) || !Date(toText, out var to) || from > to)
        {
            error = "from and to must be valid dates in ascending order.";
            return false;
        }

        if (sort is not null && !sort.Equals("asc", StringComparison.OrdinalIgnoreCase) &&
            !sort.Equals("desc", StringComparison.OrdinalIgnoreCase))
        {
            error = "sort must be asc or desc.";
            return false;
        }

        if (!Number(pageText, 1, 1000, 1, out var page) ||
            !Number(pageSizeText, 1, 200, 50, out var pageSize))
        {
            error = "page must be 1–1000 and pageSize must be 1–200.";
            return false;
        }

        if ((long)page * pageSize > 10_000)
        {
            error = "Only the first 10,000 matching records can be paged; narrow the filters.";
            return false;
        }

        parameters = new LogSearchParameters(service, level?.Trim(), text, from, to,
            sort?.Equals("asc", StringComparison.OrdinalIgnoreCase) == true, page, pageSize, resolution);
        return true;
    }

    private static bool Single(IQueryCollection query, string name, out string? value)
    {
        value = null;
        if (!query.TryGetValue(name, out StringValues values)) return true;
        if (values.Count != 1) return false;
        value = string.IsNullOrWhiteSpace(values[0]) ? null : values[0];
        return true;
    }

    private static bool Date(string? value, out DateTimeOffset? date)
    {
        date = null;
        if (value is null) return true;
        if (!DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)) return false;
        date = parsed;
        return true;
    }

    private static bool Number(string? value, int min, int max, int defaultValue, out int number)
    {
        number = defaultValue;
        if (value is null) return true;
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number)
               && number >= min && number <= max;
    }
}
