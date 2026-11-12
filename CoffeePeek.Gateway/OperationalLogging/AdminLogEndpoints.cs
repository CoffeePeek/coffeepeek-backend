using System.Globalization;
using System.Text;
using System.Text.Json;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Web.Logging;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CoffeePeek.Gateway.OperationalLogging;

public static class AdminLogEndpoints
{
    public static IServiceCollection AddAdminLogs(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(new OperationalLogArchive(configuration["OperationalLogs:Path"]));
        services.AddSingleton<LogResolutionStore>();
        services.AddSingleton<OperationalLogReader>();
        return services;
    }

    public static IEndpointRouteBuilder MapAdminLogs(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/admin/logs")
            .RequireAuthorization(RoleConsts.Admin)
            .WithTags("Admin Logs");

        group.MapGet("", ListAsync).WithName("GetAdminLogs");
        group.MapGet("/export", ExportAsync).WithName("ExportAdminLogs");
        group.MapPut("/resolution", SetResolutionAsync).WithName("SetAdminLogResolution");
        return endpoints;
    }

    private static async Task<IResult> SetResolutionAsync(HttpContext context, LogResolutionRequest request,
        OperationalLogReader reader, LogResolutionStore store, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (context.User.GetUserId() is not { } adminId || adminId == Guid.Empty)
            return Results.Forbid();

        if (request.Ids is not { Length: >= 1 and <= 200 } || request.Resolved is not { } resolved ||
            !request.Ids.All(LogEntryId.IsValid))
            return Results.BadRequest(new
            {
                errorCode = "INVALID_LOG_RESOLUTION",
                message = "Provide 1 to 200 log IDs and the desired resolution state."
            });

        var ids = request.Ids.Select(id => id!).Distinct(StringComparer.Ordinal).ToArray();
        if (!await reader.ContainsErrorsAsync(ids, ct))
            return Results.NotFound(new
            {
                errorCode = "LOG_ERROR_NOT_FOUND",
                message = "One or more error entries are no longer available. Refresh the list and try again."
            });

        await store.SetAsync(ids, resolved, adminId, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> ListAsync(HttpContext context, OperationalLogReader reader,
        CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!LogSearchParameters.TryParse(context.Request.Query, out var parameters, out var error))
            return Invalid(error);
        return Results.Ok(await reader.SearchAsync(parameters!, ct));
    }

    private static async Task<IResult> ExportAsync(HttpContext context, OperationalLogReader reader,
        CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!LogSearchParameters.TryParse(context.Request.Query, out var parameters, out var error))
            return Invalid(error);

        var formats = context.Request.Query["format"];
        if (formats.Count > 1 || formats.Count == 1 &&
            !formats[0]!.Equals("csv", StringComparison.OrdinalIgnoreCase) &&
            !formats[0]!.Equals("jsonl", StringComparison.OrdinalIgnoreCase))
            return Invalid("format must be csv or jsonl.");
        var format = formats.Count == 0 ? "csv" : formats[0]!.ToLowerInvariant();

        var page = await reader.ExportAsync(parameters!, ct);
        if (page.Total > 10_000)
            return Results.UnprocessableEntity(new
            {
                errorCode = "LOG_EXPORT_TOO_LARGE",
                message = "More than 10,000 records match. Narrow the filters and retry."
            });

        var fileName = $"coffeepeek-logs-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}.{format}";
        return format == "csv"
            ? Results.File(Csv(page.Items), "text/csv; charset=utf-8", fileName)
            : Results.File(JsonLines(page.Items), "application/x-ndjson; charset=utf-8", fileName);
    }

    private static IResult Invalid(string? message) => Results.BadRequest(new
    {
        errorCode = "INVALID_LOG_QUERY",
        message
    });

    private static byte[] Csv(IReadOnlyList<LogEntry> entries)
    {
        var builder = new StringBuilder(
            "timestampUtc,service,level,category,eventId,message,exception,correlationId,traceId,id,resolvedAtUtc,resolvedBy\r\n");
        foreach (var entry in entries)
        {
            string?[] values =
            [
                entry.TimestampUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                entry.Service, entry.Level, entry.Category,
                entry.EventId?.ToString(CultureInfo.InvariantCulture), entry.Message,
                entry.Exception, entry.CorrelationId, entry.TraceId, entry.Id,
                entry.Resolution?.ResolvedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                entry.Resolution?.ResolvedBy.ToString()
            ];
            builder.AppendJoin(',', values.Select(Cell)).Append("\r\n");
        }

        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        var bytes = utf8.GetBytes(builder.ToString());
        return [.. utf8.GetPreamble(), .. bytes];
    }

    private static string Cell(string? value)
    {
        value ??= string.Empty;
        var first = value.AsSpan().TrimStart();
        if (!first.IsEmpty && (first[0] is '=' or '+' or '-' or '@'))
            value = "'" + value;
        return '"' + value.Replace("\"", "\"\"", StringComparison.Ordinal) + '"';
    }

    private static byte[] JsonLines(IReadOnlyList<LogEntry> entries)
    {
        var builder = new StringBuilder();
        foreach (var entry in entries)
            builder.AppendLine(JsonSerializer.Serialize(entry, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        return Encoding.UTF8.GetBytes(builder.ToString());
    }
}
