using LedgerVault.Application.Interfaces;
using Serilog;
using Serilog.Events;

namespace LedgerVault.Infrastructure.Logging;

public static class LoggingConfigurator
{
    public const long MaxFileSizeBytes = 10 * 1024 * 1024;
    public const int RetainedFileCount = 14;

    public static ILogger CreateLogger(IAppPaths appPaths, CorrelationContext correlationContext)
    {
        Directory.CreateDirectory(appPaths.LogsDirectory);
        var logFilePath = Path.Combine(appPaths.LogsDirectory, "ledgervault-.log");

        return new LoggerConfiguration()
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .Enrich.With(new CorrelationIdEnricher(correlationContext))
            .Enrich.With(new SensitiveDataMaskingEnricher())
            .WriteTo.File(
                path: logFilePath,
                rollingInterval: RollingInterval.Day,
                rollOnFileSizeLimit: true,
                fileSizeLimitBytes: MaxFileSizeBytes,
                retainedFileCountLimit: RetainedFileCount,
                shared: true,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] [cid:{CorrelationId}] {SourceContext} {Message:lj}{NewLine}{Exception}")
            .CreateLogger();
    }
}
