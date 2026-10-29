using System.Diagnostics;
using System.IO;
using ClassroomToolkit.App.Paint;
using ClassroomToolkit.App.Settings;
using ClassroomToolkit.App.UI.Themes;
using ClassroomToolkit.Application.Abstractions;
using ClassroomToolkit.Application.UseCases.RollCall;
using ClassroomToolkit.Infra.Logging;
using ClassroomToolkit.Infra.Settings;
using ClassroomToolkit.Infra.Storage;
using ClassroomToolkit.IO;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WpfApplication = System.Windows.Application;
using ClassroomToolkit.App.RollCall;

namespace ClassroomToolkit.App.Startup;

/// <summary>
/// Owns the application's composition root. Feature registration stays here so the WPF
/// lifecycle does not need to know how a feature is assembled or which adapter it selects.
/// </summary>
internal static class AppCompositionRoot
{
    internal static IServiceProvider Build(WpfApplication application, string appDataDirectory)
    {
        SweepOrphanAtomicTempFiles(appDataDirectory);
        var services = CreateServices(application, appDataDirectory);
        var serviceProvider = services.BuildServiceProvider();
        WireInfraDiagnosticsSink(serviceProvider);
        return serviceProvider;
    }

    // 硬杀/断电可能把 WriteAtomically 的临时件留在完成与替换之间（finally 清理无法执行）。
    // 启动时对设置目录与学生数据根做 best-effort 清扫；一小时阈值保证并行实例的在途
    // 写入（临时件 mtime 必然更新）不会被误删。墨迹 sidecar 旁路残留由既有孤儿清扫处理。
    private static void SweepOrphanAtomicTempFiles(string appDataDirectory)
    {
        AtomicFileReplaceUtility.SweepOrphanTempFiles(appDataDirectory, TimeSpan.FromHours(1));
        AtomicFileReplaceUtility.SweepOrphanTempFiles(
            Path.GetDirectoryName(StudentResourceLocator.ResolveStudentWorkbookPath()) ?? string.Empty,
            TimeSpan.FromHours(1));
    }

    // Registration is separate from activation so constructor dependencies can be
    // checked without loading settings, creating windows, or starting runtime adapters.
    internal static IServiceCollection CreateServices(WpfApplication application, string appDataDirectory)
    {
        ArgumentNullException.ThrowIfNull(application);
        ArgumentException.ThrowIfNullOrWhiteSpace(appDataDirectory);

        var services = new ServiceCollection();
        AddConfigurationAndSettings(services);
        AddApplicationSettings(services, application);
        AddSharedInkServices(services);
        AddRollCallFeature(services);
        AddPaintFeature(services);
        AddPhotoFeature(services);
        AddShell(services);
        AddLogging(services, appDataDirectory);
        return services;
    }

    private static void AddConfigurationAndSettings(IServiceCollection services)
    {
        services.AddSingleton<IConfigurationService, ConfigurationService>();
        services.AddSingleton<ISettingsDocumentStore>(provider =>
        {
            var configuration = provider.GetRequiredService<IConfigurationService>();
            var fallbackToIni = TryBootstrapSettingsDocumentMigration(configuration);
            if (fallbackToIni)
            {
                return new SettingsDocumentStoreAdapter(configuration.SettingsIniPath);
            }

            return configuration.SettingsDocumentFormat switch
            {
                SettingsDocumentFormat.Json => new JsonSettingsDocumentStoreAdapter(configuration.SettingsDocumentPath),
                _ => new SettingsDocumentStoreAdapter(configuration.SettingsDocumentPath)
            };
        });
    }

    private static void AddRollCallFeature(IServiceCollection services)
    {
        services.AddSingleton<IRollCallWorkbookStore>(_ => new RollCallWorkbookStoreAdapter());
        services.AddSingleton<RollCallWorkbookUseCase>();
        services.AddSingleton<ClassroomToolkit.Services.Input.GlobalHookService>();
        services.AddSingleton<ClassroomToolkit.Services.Speech.SpeechService>();
        services.AddSingleton<IRollCallWindowFactory, RollCallWindowFactory>();
    }

    private static void AddApplicationSettings(IServiceCollection services, WpfApplication application)
    {
        services.AddSingleton<AppSettingsService>();
        services.AddSingleton<ThemeManager>(_ => new ThemeManager(application));
        services.AddSingleton(provider =>
        {
            var settingsService = provider.GetRequiredService<AppSettingsService>();
            var settings = settingsService.Load();
            var presetInitialization = PresetSchemePolicies.ResolveInitialization(settings);
            var uiDefaultsInitialization = UiDefaultsBootstrapOptimizationPolicy.Resolve(settings);
            if (presetInitialization.ShouldPersist || uiDefaultsInitialization.ShouldPersist)
            {
                try
                {
                    settingsService.Save(settings);
                    Debug.WriteLine(
                        $"[PresetInit] persisted auto-init applied={presetInitialization.AppliedRecommendation} scheme={presetInitialization.FinalScheme} adaptiveSignal={presetInitialization.RecommendationHasAdaptiveSignal} reason={presetInitialization.RecommendationReason}");
                    Debug.WriteLine(
                        $"[UiDefaultsInit] persisted inkPathOptimized={uiDefaultsInitialization.InkPathOptimized} launcherReset={uiDefaultsInitialization.LauncherPositionReset} toolbarReset={uiDefaultsInitialization.PaintToolbarPositionReset}");
                }
                catch (Exception ex) when (AppGlobalExceptionHandling.IsNonFatal(ex))
                {
                    Debug.WriteLine(
                        $"[PresetInit] persist failed applied={presetInitialization.AppliedRecommendation} scheme={presetInitialization.FinalScheme} adaptiveSignal={presetInitialization.RecommendationHasAdaptiveSignal} reason={presetInitialization.RecommendationReason} error={ex.Message}");
                }
            }

            return settings;
        });
    }

    private static void AddShell(IServiceCollection services)
    {
        services.AddSingleton<ClassroomToolkit.App.MainViewModel>();
        services.AddSingleton<Windowing.IWindowOrchestrator, Windowing.WindowOrchestrator>();
        services.AddSingleton<MainWindow>();
    }

    private static void AddPaintFeature(IServiceCollection services)
    {
        services.AddSingleton<IPaintWindowFactory, PaintWindowFactory>();
        services.AddSingleton<Paint.IPaintWindowOrchestrator, Paint.PaintWindowOrchestrator>();
    }

    private static void AddPhotoFeature(IServiceCollection services)
    {
        services.AddSingleton<Photos.IImageManagerWindowFactory, Photos.ImageManagerWindowFactory>();
    }

    private static void AddSharedInkServices(IServiceCollection services)
    {
        services.AddSingleton<Ink.InkPersistenceService>();

        services.AddSingleton<Ink.InkExportOptions>();
        services.AddSingleton<Ink.InkExportService>();
    }

    private static void AddLogging(IServiceCollection services, string appDataDirectory)
    {
        services.AddSingleton<ILoggerProvider>(_ => new FileLoggerProvider(
            Path.Combine(appDataDirectory, "logs"),
            resetExistingLogsOnStartup: false));
        services.AddLogging(builder =>
        {
#if DEBUG
            builder.SetMinimumLevel(LogLevel.Debug);
#else
            builder.SetMinimumLevel(LogLevel.Information);
#endif
            builder.AddConsole();
        });
    }

    private static void WireInfraDiagnosticsSink(IServiceProvider serviceProvider)
    {
        // Infra 存储层降级事件转发到文件日志：Release 无调试器时备份/快照失败才可留痕。
        // Sink 在组合根构建完成后接线，经 DI 解析出的 ILoggerFactory 与注册的 FileLoggerProvider 同源。
        var infraLogger = serviceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("ClassroomToolkit.Infra");
        InfraDiagnosticsLog.SetSink(message => LogInfraDiagnostics(infraLogger, message));
    }

    private static readonly Action<ILogger, string, Exception?> LogInfraDiagnosticsDelegate =
        LoggerMessage.Define<string>(
            LogLevel.Warning,
            new EventId(1, "InfraDiagnostics"),
            "Infra degradation: {Message}");

    private static void LogInfraDiagnostics(ILogger logger, string message)
    {
        LogInfraDiagnosticsDelegate(logger, message, null);
    }

    private static bool TryBootstrapSettingsDocumentMigration(IConfigurationService configuration)
    {
        var decision = SettingsDocumentBootstrapMigrationPolicy.Resolve(
            configuration.SettingsDocumentFormat,
            File.Exists(configuration.SettingsDocumentPath),
            File.Exists(configuration.SettingsIniPath));
        var migrated = SettingsDocumentBootstrapMigrationExecutor.TryMigrate(
            decision,
            configuration.SettingsIniPath,
            configuration.SettingsDocumentPath,
            (iniPath, jsonPath, overwriteJson) =>
                new SettingsDocumentMigrationService().MigrateIniToJson(iniPath, jsonPath, overwriteJson).Migrated,
            message => Debug.WriteLine(message));

        var fallbackToIni = decision.ShouldMigrate && !migrated;
        if (fallbackToIni)
        {
            Debug.WriteLine(
                $"[SettingsMigration] bootstrap migration failed; fallback to INI source={configuration.SettingsIniPath}");
        }

        return fallbackToIni;
    }
}
