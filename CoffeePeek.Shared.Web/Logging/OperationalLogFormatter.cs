using System.Globalization;
using System.Text.Json;
using Serilog.Events;
using Serilog.Formatting;

namespace CoffeePeek.Shared.Web.Logging;

/// <summary>Writes one readable, redacted JSON object per line.</summary>
public sealed class OperationalLogFormatter(string service) : ITextFormatter
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public void Format(LogEvent logEvent, TextWriter output)
    {
        var entry = new OperationalLogEntry(
            logEvent.Timestamp.ToUniversalTime(),
            service,
            logEvent.Level.ToString(),
            Bound(PropertyText(logEvent, "SourceContext") ?? "Application", 256),
            GetEventId(logEvent),
            Bound(SensitiveDataRedactor.Redact(logEvent.RenderMessage(CultureInfo.InvariantCulture)), 8192),
            logEvent.Exception is null ? null : Bound(SensitiveDataRedactor.Redact(logEvent.Exception.ToString()), 32768),
            Bound(PropertyText(logEvent, "CorrelationId"), 128),
            Bound(logEvent.TraceId?.ToString() ?? PropertyText(logEvent, "TraceId"), 128));

        output.Write(JsonSerializer.Serialize(entry, JsonOptions));
        output.WriteLine();
    }

    private static string? PropertyText(LogEvent logEvent, string name) =>
        logEvent.Properties.TryGetValue(name, out var value) && value is ScalarValue { Value: not null } scalar
            ? SensitiveDataRedactor.Redact(Convert.ToString(scalar.Value, CultureInfo.InvariantCulture))
            : null;

    internal static int? GetEventId(LogEvent logEvent)
    {
        if (!logEvent.Properties.TryGetValue("EventId", out var value))
            return null;

        if (value is StructureValue structure)
            value = structure.Properties.FirstOrDefault(p => p.Name == "Id")?.Value;

        return value is ScalarValue { Value: int id } ? id : null;
    }

    private static string? Bound(string? value, int limit) =>
        value is { Length: > 0 } && value.Length > limit ? value[..limit] + "…" : value;
}
