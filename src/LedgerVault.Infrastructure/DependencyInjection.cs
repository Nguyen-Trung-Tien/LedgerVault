using LedgerVault.Application.Interfaces;
using LedgerVault.Infrastructure.Concurrency;
using LedgerVault.Infrastructure.Config;
using LedgerVault.Infrastructure.Database;
using LedgerVault.Infrastructure.Import;
using LedgerVault.Infrastructure.Logging;
using LedgerVault.Infrastructure.Paths;
using LedgerVault.Infrastructure.Security;
using LedgerVault.Infrastructure.Storage;
using LedgerVault.Infrastructure.Updates;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;

namespace LedgerVault.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddLedgerVaultInfrastructure(
        this IServiceCollection services,
        string? customBaseDirectory = null)
    {
        var appPaths = new AppPaths(customBaseDirectory);
        var correlationContext = new CorrelationContext();
        var serilogLogger = LoggingConfigurator.CreateLogger(appPaths, correlationContext);

        Log.Logger = serilogLogger;

        services.AddSingleton<IAppPaths>(appPaths);
        services.AddSingleton(correlationContext);
        services.AddSingleton<ICorrelationContext>(correlationContext);
        services.AddLogging(builder =>
        {
            builder.ClearProviders();
            builder.AddSerilog(serilogLogger, dispose: true);
        });

        services.AddSingleton<ISafePathValidator, SafePathValidator>();
        services.AddSingleton<IFileSystemGuard, FileSystemGuard>();
        services.AddSingleton<LedgerVault.Application.Common.IVaultClock, LedgerVault.Application.Common.SystemVaultClock>();
        services.AddSingleton<IKeyStore, DpapiKeyStore>();
        services.AddSingleton<ISecretStorePort, DpapiSecretStorePort>();
        services.AddSingleton<ISettingsService, SettingsStore>();
        services.AddSingleton<ISqliteConnectionFactory, SqliteConnectionFactory>();
        services.AddSingleton<IFxRateService, FxRateService>();
        services.AddSingleton<IMigrationRunner, MigrationRunner>();
        services.AddSingleton<ISeedRunner, SeedRunner>();
        services.AddSingleton<IAuditLogService, AuditLogService>();
        services.AddSingleton<IVaultCryptoService, VaultCryptoService>();
        services.AddSingleton<IAppLockService, AppLockService>();
        services.AddSingleton<IVaultService, VaultService>();
        services.AddSingleton<ILedgerService, LedgerService>();
        services.AddSingleton<IAccountService, AccountService>();
        services.AddSingleton<ICategoryService, CategoryService>();
        services.AddSingleton<IFinancialHealthService, FinancialHealthService>();
        services.AddSingleton<IBackupRestoreService, BackupRestoreService>();
        services.AddSingleton<IStatementImportService, StatementImportService>();
        services.AddSingleton<IBudgetService, BudgetService>();
        services.AddSingleton<IRecurringService, RecurringService>();
        services.AddSingleton<IDebtService, DebtService>();
        services.AddSingleton<IAssetService, AssetService>();
        services.AddSingleton<IForecastService, ForecastService>();
        services.AddSingleton<IReceiptVaultService, ReceiptVaultService>();
        services.AddSingleton<IBackgroundTaskRunner, BackgroundTaskRunner>();
        services.AddSingleton<IDatabaseBootstrapper, DatabaseBootstrapper>();
        services.AddSingleton<IAppUpdateService, AppUpdateService>();

        return services;
    }
}
