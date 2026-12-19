using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinControl.App.Services;
using WinControl.Core.Interfaces;
using WinControl.Core.Models;
using WinControl.Modules;

namespace WinControl.App.ViewModels;

public sealed partial class ModuleCardViewModel(ModuleDescriptor descriptor, Navigator navigator) : ObservableObject
{
    public ModuleDescriptor Descriptor { get; } = descriptor;

    public string OperationsSummary { get; } =
        $"{descriptor.Operations.Count(o => o.Status == ImplementationStatus.Implemented)} of {descriptor.Operations.Count} operations implemented";

    [ObservableProperty]
    private ModuleScanState? _state;

    [RelayCommand]
    private void Open() => navigator.OpenModule(Descriptor.Id);
}

public sealed partial class DashboardViewModel : PageViewModel
{
    private readonly IDiscoveryEngine _engine;
    private readonly IComponentCatalog _catalog;

    public DashboardViewModel(IDiscoveryEngine engine, IComponentCatalog catalog, Navigator navigator)
    {
        _engine = engine;
        _catalog = catalog;
        foreach (var m in engine.Modules)
            Modules.Add(new ModuleCardViewModel(m.Descriptor, navigator) { State = engine.States.First(s => s.ModuleId == m.Descriptor.Id) });

        Profile = engine.System;
        engine.SystemProfileChanged += (_, p) => Ui.Run(() => Profile = p);
        engine.ModuleStateChanged += (_, s) => Ui.Run(() =>
        {
            var card = Modules.FirstOrDefault(c => c.Descriptor.Id == s.ModuleId);
            if (card is not null) card.State = s;
            IsScanning = engine.States.Any(x => x.Status == ScanStatus.Scanning);
        });
        catalog.ModuleUpdated += (_, _) => Ui.Run(UpdateStats);
        UpdateStats();
    }

    public override string Title => "Dashboard";

    public ObservableCollection<ModuleCardViewModel> Modules { get; } = [];

    public int PlannedModuleCount => ModuleCatalog.Planned.Count;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProfileWarnings))]
    private SystemProfile? _profile;

    public bool HasProfileWarnings => Profile?.Warnings.Count > 0;

    [ObservableProperty]
    private bool _isScanning;

    [ObservableProperty]
    private int _totalComponents;

    [ObservableProperty]
    private int _runningCount;

    [ObservableProperty]
    private int _disabledCount;

    [ObservableProperty]
    private int _protectedCount;

    [RelayCommand]
    private async Task ScanAllAsync()
    {
        IsScanning = true;
        try
        {
            await _engine.RefreshSystemProfileAsync();
            await _engine.ScanAllAsync();
        }
        finally
        {
            IsScanning = _engine.States.Any(x => x.Status == ScanStatus.Scanning);
        }
    }

    private void UpdateStats()
    {
        var all = _catalog.Search(new ComponentQuery(Limit: int.MaxValue));
        TotalComponents = all.Count;
        RunningCount = all.Count(c => c.State.HasFlag(ComponentState.Running));
        DisabledCount = all.Count(c => c.State.HasFlag(ComponentState.Disabled));
        ProtectedCount = all.Count(c => c.IsProtected);
    }
}
