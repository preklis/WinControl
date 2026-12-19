using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinControl.App.Services;
using WinControl.Core.Interfaces;
using WinControl.Core.Models;
using WinControl.Modules.Gaming;

namespace WinControl.App.ViewModels;

/// <summary>One setting in the game-profile table.</summary>
public sealed partial class GamingRowViewModel(PerformanceTweak tweak, GamingViewModel owner) : ObservableObject
{
    public PerformanceTweak Tweak { get; } = tweak;
    public string Name => Tweak.Name;
    public string Description => Tweak.Description;
    public string Effect => Tweak.Effect;
    public string TradeOff => Tweak.TradeOff;
    public string Target => Tweak.Target;
    public string Source => Tweak.Source;

    public string Needs => (Tweak.RequiresElevation, Tweak.RequiresRestart) switch
    {
        (true, true) => "Admin · restart",
        (true, false) => "Admin",
        (false, true) => "Restart",
        _ => "—",
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Current), nameof(AtTarget), nameof(Available), nameof(CanApply), nameof(StatusText))]
    private ComponentInfo? _component;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRevert))]
    private bool _hasBackup;

    public string Current => Component?.GetProperty("Current") ?? "Reading…";
    public bool Available => Component?.State.HasFlag(ComponentState.Installed) == true;
    public bool AtTarget => Component?.GetProperty("Matches profile") == "Yes";
    public bool CanApply => Available && !AtTarget;
    public bool CanRevert => HasBackup;

    public string StatusText => Component is null ? string.Empty
        : !Available ? Component.GetProperty("Unavailable because") ?? "Not available"
        : AtTarget ? "Matches the game profile"
        : "Differs from the game profile";

    [RelayCommand]
    private Task ApplyAsync() => owner.ApplyAsync([this]);

    [RelayCommand]
    private Task RevertAsync() => owner.RevertAsync(this);
}

public sealed partial class GamingViewModel : PageViewModel
{
    private readonly IDiscoveryEngine _engine;
    private readonly IComponentCatalog _catalog;
    private readonly ChangeRunner _runner;
    private readonly GamingManagementProvider _management;
    private readonly IManagementModule _module;

    public GamingViewModel(
        IDiscoveryEngine engine, IComponentCatalog catalog, ChangeRunner runner, GamingTweaks tweaks,
        GamingManagementProvider management, TelemetryViewModel telemetry, IElevationService elevation, IAppSettings settings)
    {
        _engine = engine;
        _catalog = catalog;
        _runner = runner;
        _management = management;
        _module = engine.GetModule(GamingModule.ModuleId)!;
        Telemetry = telemetry;
        IsElevated = elevation.IsElevated;
        Settings = settings;

        foreach (var t in tweaks.All)
            Rows.Add(new GamingRowViewModel(t, this));

        catalog.ModuleUpdated += (_, id) =>
        {
            if (id == GamingModule.ModuleId) Ui.Run(() => _ = LoadAsync());
        };
        settings.Changed += (_, _) => Ui.Run(() => { OnPropertyChanged(nameof(InspectOnly)); OnPropertyChanged(nameof(HasDiffering)); });
        _ = LoadAsync();
    }

    public override string Title => "Gaming";

    public TelemetryViewModel Telemetry { get; }

    public IAppSettings Settings { get; }

    public bool IsElevated { get; }

    public bool InspectOnly => Settings.ReadOnlyMode;

    public ObservableCollection<GamingRowViewModel> Rows { get; } = [];

    [ObservableProperty]
    private string _scope = string.Empty;

    [ObservableProperty]
    private string? _lastResult;

    [ObservableProperty]
    private bool _restartPending;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDiffering))]
    private int _differing;

    public bool HasDiffering => Differing > 0 && !InspectOnly;

    [ObservableProperty]
    private bool _isBusy;

    public override Task OnNavigatedToAsync() => _engine.ScanModuleAsync(GamingModule.ModuleId);

    private async Task LoadAsync()
    {
        foreach (var row in Rows)
        {
            row.Component = _catalog.Find(GamingModule.ModuleId, row.Tweak.Id);
            row.HasBackup = await _management.LatestBackupAsync(row.Tweak.Id) is not null;
        }
        Differing = Rows.Count(r => r.CanApply);
        var unavailable = Rows.Count(r => r.Component is not null && !r.Available);
        Scope = $"{Rows.Count} settings · {(Differing == 0 ? "all available settings match the game profile" : $"{Differing} differ from the game profile")}"
                + (unavailable > 0 ? $" · {unavailable} not available on this PC" : string.Empty);
    }

    [RelayCommand]
    private Task ApplyAllAsync() => ApplyAsync(Rows.Where(r => r.CanApply).ToList());

    internal async Task ApplyAsync(IReadOnlyList<GamingRowViewModel> rows)
    {
        if (rows.Count == 0 || IsBusy) return;
        IsBusy = true;
        try
        {
            var items = rows.Where(r => r.Component is not null)
                .Select(r => (r.Component!, new OperationRequest(GamingModule.ApplyOperation))).ToList();
            var results = await _runner.RunAsync(_module, items, rows.Count > 1 ? "Apply the game profile" : null);
            Report(results);
        }
        finally { IsBusy = false; }
    }

    internal async Task RevertAsync(GamingRowViewModel row)
    {
        if (row.Component is null || IsBusy) return;
        IsBusy = true;
        try
        {
            Report(await _runner.RunAsync(_module, row.Component, new OperationRequest(GamingModule.RevertOperation)));
        }
        finally { IsBusy = false; }
    }

    private void Report(IReadOnlyList<OperationResult> results)
    {
        if (results.Count == 0) return;
        LastResult = ChangeRunner.Summarize(results);
        if (results.Any(r => r.RestartRequired)) RestartPending = true;
    }
}
