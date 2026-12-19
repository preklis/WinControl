using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinControl.App.Services;
using WinControl.Core.Interfaces;
using WinControl.Core.Models;
using WinControl.Infrastructure.Database;
using WinControl.Modules;

namespace WinControl.App.ViewModels;

public sealed record SearchResult(ComponentInfo Component, string ModuleName);

public sealed partial class SearchViewModel : PageViewModel
{
    private readonly IComponentCatalog _catalog;
    private readonly IDiscoveryEngine _engine;
    private readonly Navigator _navigator;

    public SearchViewModel(IComponentCatalog catalog, IDiscoveryEngine engine, Navigator navigator)
    {
        _catalog = catalog;
        _engine = engine;
        _navigator = navigator;
        catalog.ModuleUpdated += (_, _) => Ui.Run(Run);
    }

    public override string Title => "Search";

    public ObservableCollection<SearchResult> Results { get; } = [];

    [ObservableProperty]
    private string _query = string.Empty;

    [ObservableProperty]
    private string _summary = "Type to search every discovered component across all modules.";

    partial void OnQueryChanged(string value) => Run();

    [RelayCommand]
    private void Open(SearchResult? result)
    {
        if (result is not null)
            _navigator.OpenModule(result.Component.ModuleId, result.Component.Key);
    }

    private void Run()
    {
        Results.Clear();
        if (string.IsNullOrWhiteSpace(Query))
        {
            Summary = $"Type to search {_catalog.TotalCount:N0} discovered components across all modules.";
            return;
        }
        var names = _engine.Modules.ToDictionary(m => m.Descriptor.Id, m => m.Descriptor.Name, StringComparer.OrdinalIgnoreCase);
        var hits = _catalog.Search(new ComponentQuery(Query, Limit: 500));
        foreach (var c in hits)
            Results.Add(new SearchResult(c, names.GetValueOrDefault(c.ModuleId, c.ModuleId)));
        Summary = hits.Count == 500 ? "Showing the first 500 matches." : $"{hits.Count:N0} match(es).";
    }
}

public sealed partial class HistoryViewModel(IChangeHistoryStore store) : PageViewModel
{
    public override string Title => "Change history";

    public ObservableCollection<ChangeRecord> Records { get; } = [];

    [ObservableProperty]
    private string? _error;

    public override async Task OnNavigatedToAsync()
    {
        try
        {
            var list = await store.GetRecentAsync();
            Records.Clear();
            foreach (var r in list) Records.Add(r);
            Error = null;
        }
        catch (Exception ex)
        {
            Error = $"Could not load history: {ex.Message}";
        }
    }
}

public sealed partial class BackupsViewModel(IBackupStore store, IDiscoveryEngine engine) : PageViewModel
{
    public override string Title => "Backups";

    public ObservableCollection<BackupRecord> Backups { get; } = [];

    [ObservableProperty]
    private string? _status;

    public override async Task OnNavigatedToAsync()
    {
        try
        {
            var list = await store.GetAllAsync();
            Backups.Clear();
            foreach (var b in list) Backups.Add(b);
        }
        catch (Exception ex)
        {
            Status = $"Could not load backups: {ex.Message}";
        }
    }

    private bool CanRestore(BackupRecord? b) => b is { Restored: false } && engine.GetModule(b.ModuleId)?.Management is not null;

    [RelayCommand(CanExecute = nameof(CanRestore))]
    private async Task RestoreAsync(BackupRecord? backup)
    {
        if (backup is null || engine.GetModule(backup.ModuleId)?.Management is not { } management) return;

        var answer = MessageBox.Show(
            $"Restore '{backup.ComponentKey}' to the configuration saved on {backup.CreatedAt.ToLocalTime():g}?\n\n{backup.Description}",
            "Restore backup", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        var result = await management.RestoreAsync(backup, CancellationToken.None);
        Status = result.Message;
        await engine.ScanModuleAsync(backup.ModuleId);
        await OnNavigatedToAsync();
    }
}

public sealed record OperationRow(string Module, OperationDescriptor Operation);

public sealed class OperationsViewModel(IDiscoveryEngine engine) : PageViewModel
{
    public override string Title => "Operations & roadmap";

    public IReadOnlyList<OperationRow> Operations { get; } =
        engine.Modules.SelectMany(m => m.Descriptor.Operations.Select(o => new OperationRow(m.Descriptor.Name, o))).ToList();

    public IReadOnlyList<ModuleDescriptor> Implemented { get; } = engine.Modules.Select(m => m.Descriptor).ToList();

    public IReadOnlyList<PlannedModule> Planned { get; } = ModuleCatalog.Planned;
}

public sealed partial class SettingsViewModel : PageViewModel
{
    private readonly ThemeService _theme;
    private readonly IAppSettings _settings;

    public SettingsViewModel(ThemeService theme, IAppSettings settings, WinControlDatabase database, IDiscoveryEngine engine, IElevationService elevation)
    {
        _theme = theme;
        _settings = settings;
        _selectedTheme = theme.Current;
        DatabasePath = database.DatabasePath;
        IsElevated = elevation.IsElevated;
        AnyModuleSupportsChanges = engine.Modules.Any(m => m.Management is not null);
    }

    public override string Title => "Settings";

    public IReadOnlyList<AppTheme> Themes { get; } = Enum.GetValues<AppTheme>();

    public string DatabasePath { get; }

    public string DataFolder => Path.GetDirectoryName(DatabasePath)!;

    public bool IsElevated { get; }

    public bool AnyModuleSupportsChanges { get; }

    [ObservableProperty]
    private AppTheme _selectedTheme;

    partial void OnSelectedThemeChanged(AppTheme value) => _theme.Apply(value);

    public bool ReadOnlyMode
    {
        get => _settings.ReadOnlyMode;
        set
        {
            if (!value && _settings.ReadOnlyMode)
            {
                var answer = MessageBox.Show(
                    "Turning off read-only mode allows WinControl to modify your system. Every change still shows a preview, " +
                    "requires confirmation, and backs up the original configuration first.\n\nTurn off read-only mode?",
                    "Allow modifications", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (answer != MessageBoxResult.Yes)
                {
                    OnPropertyChanged();
                    return;
                }
            }
            _settings.ReadOnlyMode = value;
            OnPropertyChanged();
        }
    }

    [RelayCommand]
    private void OpenDataFolder() => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{DataFolder}\"") { UseShellExecute = true });
}
