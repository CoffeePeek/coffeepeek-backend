using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Events;
using Serilog.Sinks.SystemConsole.Themes;

namespace CoffeePeek.Shared.Web.Logging;

public static class SerilogExtensions
{
    private const string ConsoleTemplate =
        "[{Timestamp:HH:mm:ss} {Level:u3}] {SourceContext} {Message:lj}{NewLine}{Exception}";

    public static WebApplicationBuilder AddSerilogLogging(this WebApplicationBuilder builder, string service)
    {
        var logger = ConfigureLogger(builder, service).CreateLogger();
        builder.Host.UseSerilog(logger, dispose: true);
        RegisterRetention(builder.Services, builder.Configuration["OperationalLogs:Path"], service);
        return builder;
    }

    public static HostApplicationBuilder AddSerilogLogging(this HostApplicationBuilder builder, string service)
    {
        var logger = ConfigureLogger(builder, service).CreateLogger();
        builder.Services.AddLogging(logging =>
        {
            logging.ClearProviders();
            logging.AddSerilog(logger, dispose: true);
        });
        RegisterRetention(builder.Services, builder.Configuration["OperationalLogs:Path"], service);
        return builder;
    }

    private static LoggerConfiguration ConfigureLogger(IHostApplicationBuilder builder, string service)
    {
        var archive = new OperationalLogArchive(builder.Configuration["OperationalLogs:Path"]);
        Directory.CreateDirectory(archive.DirectoryPath);

        return new LoggerConfiguration()
            .ReadFrom.Configuration(builder.Configuration)
            .Enrich.FromLogContext()
            .Enrich.With<SensitiveDataRedactingEnricher>()
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("System", LogEventLevel.Warning)
            .MinimumLevel.Override("Yarp.ReverseProxy.Health", LogEventLevel.Error)
            .Filter.ByExcluding(logEvent =>
                logEvent.Level == LogEventLevel.Information &&
                logEvent.Properties.TryGetValue("SourceContext", out var source) &&
                source is ScalarValue { Value: string category } &&
                OperationalLogNoise.IsRoutineInformation(category, OperationalLogFormatter.GetEventId(logEvent)))
            .WriteTo.Console(outputTemplate: ConsoleTemplate,
                theme: builder.Environment.IsDevelopment() ? AnsiConsoleTheme.Code : ConsoleTheme.None)
            .WriteTo.File(new OperationalLogFormatter(service), archive.GetFilePattern(service),
                rollingInterval: RollingInterval.Day,
                fileSizeLimitBytes: 64 * 1024 * 1024,
                rollOnFileSizeLimit: true,
                retainedFileCountLimit: null,
                retainedFileTimeLimit: OperationalLogArchive.Retention);
    }

    private static void RegisterRetention(IServiceCollection services, string? path, string service)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(new OperationalLogArchive(path));
        services.AddHostedService(sp => new OperationalLogRetentionWorker(
            sp.GetRequiredService<OperationalLogArchive>(), service,
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<OperationalLogRetentionWorker>>()));
    }
}
