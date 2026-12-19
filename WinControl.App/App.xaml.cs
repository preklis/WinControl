using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using WinControl.App.Services;
using WinControl.App.ViewModels;
using WinControl.App.Views;
using WinControl.Core.Discovery;
using WinControl.Core.Interfaces;
using WinControl.Core.Services;
using WinControl.Infrastructure.Backup;
using WinControl.Infrastructure.Database;
using WinControl.Infrastructure.PowerShell;
using WinControl.Infrastructure.WindowsAPI;
using WinControl.Modules;

namespace WinControl.App;

public partial class App : Application
{
    private IHost? _host;

    private static string DataFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinControl");

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .Enrich.FromLogContext()
            .WriteTo.File(
                Path.Combine(DataFolder, "logs", "wincontrol-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}")
            .CreateLogger();

        DispatcherUnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error(args.Exception, "Unobserved task exception");
            args.SetObserved();
        };

        _host = new HostBuilder()
            .UseSerilog()
            .ConfigureServices(ConfigureServices)
            .Build();

        var services = _host.Services;
        var logger = services.GetRequiredService<ILogger<App>>();
        logger.LogInformation("WinControl starting. Elevated: {Elevated}", services.GetRequiredService<IElevationService>().IsElevated);

        try
        {
            await services.GetRequiredService<WinControlDatabase>().MigrateAsync();
        }
        catch (Exception ex)
        {
            logger.LogCritical(ex, "Database initialisation failed");
            MessageBox.Show($"Could not open the WinControl database:\n\n{ex.Message}", "WinControl", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        services.GetRequiredService<ThemeService>().Apply(services.GetRequiredService<UserPreferences>().Theme);

        var window = services.GetRequiredService<MainWindow>();
        MainWindow = window;
        window.Show();

        // Background discovery: the UI is usable immediately and fills in as modules finish.
        var engine = services.GetRequiredService<IDiscoveryEngine>();
        _ = Task.Run(async () =>
        {
            try { await engine.ScanAllAsync(); }
            catch (Exception ex) { logger.LogError(ex, "Initial scan failed"); }
        });
    }

    private static void ConfigureServices(IServiceCollection s)
    {
        // Infrastructure
        s.AddSingleton(new WinControlDatabase(WinControlDatabase.DefaultPath));
        s.AddSingleton<IScanSnapshotStore, SqliteScanSnapshotStore>();
        s.AddSingleton<IChangeHistoryStore, SqliteChangeHistoryStore>();
        s.AddSingleton<IBackupStore, SqliteBackupStore>();
        s.AddSingleton<IElevationService, ElevationService>();
        s.AddSingleton<ISystemProfileProvider, SystemProfileProvider>();
        s.AddSingleton<PowerShellRunner>();
        s.AddSingleton<BackupService>();

        // Core
        s.AddSingleton<IAppSettings, AppSettings>();
        s.AddSingleton<SafetyGuard>();
        s.AddSingleton<IComponentCatalog, ComponentCatalog>();
        s.AddSingleton<IDiscoveryEngine, DiscoveryEngine>();

        // Modules (discovered by reflection)
        foreach (var provider in ModuleCatalog.ProviderTypes)
            s.AddSingleton(provider);
        foreach (var module in ModuleCatalog.ModuleTypes)
            s.AddSingleton(typeof(IManagementModule), module);
        foreach (var support in ModuleCatalog.SupportTypes)
            s.AddSingleton(support);
        s.AddSingleton<IPerformanceMonitor, PerformanceMonitor>();

        // UI
        s.AddSingleton(UserPreferences.Load());
        s.AddSingleton<ThemeService>();
        s.AddSingleton<Navigator>();
        s.AddSingleton<ChangeRunner>();
        s.AddSingleton<TelemetryViewModel>();
        s.AddSingleton<GamingViewModel>();
        s.AddSingleton<MainViewModel>();
        s.AddSingleton<DashboardViewModel>();
        s.AddSingleton<SearchViewModel>();
        s.AddSingleton<HistoryViewModel>();
        s.AddSingleton<BackupsViewModel>();
        s.AddSingleton<OperationsViewModel>();
        s.AddSingleton<SettingsViewModel>();
        s.AddSingleton<MainWindow>();
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error(e.Exception, "Unhandled UI exception");
        MessageBox.Show($"An unexpected error occurred and was logged:\n\n{e.Exception.Message}", "WinControl",
            MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _host?.Dispose();
        Log.CloseAndFlush();
        base.OnExit(e);
    }
}
